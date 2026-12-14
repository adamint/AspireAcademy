using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Npgsql;
using RabbitMQ.Client;

static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    public static void MapAcademyFixtures(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        app.MapPut("/development/catalog/{id:int}/price", async (
            int id, PriceChange change, [FromServices] ProductStore store, CancellationToken ct) =>
            await store.SetPriceAsync(id, change.Price, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPost("/development/cache/catalog/evict", async (CancellationToken ct) =>
        {
            // Evict directly from Redis, even if the API is configured to cache responses in memory.
            await using var redis = new ServiceCollection()
                .AddLogging()
                .AddStackExchangeRedisOutputCache(options => options.Configuration = app.Configuration.GetConnectionString("cache"))
                .BuildServiceProvider();
            await redis.GetRequiredService<IOutputCacheStore>().EvictByTagAsync("catalog", ct);
            return Results.NoContent();
        });

        app.MapGet("/development/orders/{orderId:guid}", async (
            Guid orderId, [FromServices] OrderStatusStore orders, CancellationToken ct) =>
            await orders.FindAsync(orderId, ct) is { } order ? Results.Ok(order) : Results.NotFound());
        app.MapGet("/development/orders/recent/{productId:int}/{quantity:int}", async (
            int productId, int quantity, [FromServices] OrderStatusStore orders, CancellationToken ct) =>
            await orders.FindLatestAsync(productId, quantity, ct) is { } order ? Results.Ok(order) : Results.NotFound());
        app.MapPost("/development/orders/recent/{productId:int}/{quantity:int}/replay", ReplayOrderAsync);
        app.MapPost("/development/orders/write-fault", ArmOrderWriteFaultAsync);
        app.MapGet("/development/orders/write-fault", async ([FromServices] NpgsqlDataSource dataSource, CancellationToken ct) =>
        {
            await using var command = dataSource.CreateCommand("SELECT is_called FROM academy_order_write_attempts");
            return Results.Ok(new { observed = (bool)(await command.ExecuteScalarAsync(ct))! });
        });
    }

    private static async Task<IResult> ArmOrderWriteFaultAsync([FromServices] NpgsqlDataSource dataSource, CancellationToken ct)
    {
        // A sequence advance survives the failed transaction, so the broker retry can succeed.
        await using var command = dataSource.CreateCommand("""
            CREATE SEQUENCE IF NOT EXISTS academy_order_write_attempts;
            ALTER SEQUENCE academy_order_write_attempts RESTART WITH 1;
            CREATE OR REPLACE FUNCTION academy_fail_first_order_write() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF nextval('academy_order_write_attempts') = 1 THEN
                        RAISE EXCEPTION 'Academy: injected order write failure' USING ERRCODE = '40001';
                    END IF;
                    RETURN NEW;
                END;
                $$;
            CREATE OR REPLACE TRIGGER academy_order_write_fault
                BEFORE UPDATE OF delivery_count ON order_status
                FOR EACH ROW EXECUTE FUNCTION academy_fail_first_order_write();
            """);
        await command.ExecuteNonQueryAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ReplayOrderAsync(int productId, int quantity,
        [FromServices] OrderStatusStore orders, [FromServices] IConnection connection, CancellationToken ct)
    {
        var order = await orders.FindLatestAsync(productId, quantity, ct);
        if (order is null)
        {
            return Results.NotFound();
        }

        if (order.Status != "processed")
        {
            return Results.Conflict();
        }

        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(options, ct);
        await channel.BasicPublishAsync(exchange: "", routingKey: "order-placed", mandatory: true,
            basicProperties: new BasicProperties { ContentType = "application/json", Persistent = true },
            body: JsonSerializer.SerializeToUtf8Bytes(new { orderId = order.OrderId, productId, quantity }),
            cancellationToken: ct);
        return Results.Accepted();
    }

    private sealed record PriceChange(decimal Price);
}
