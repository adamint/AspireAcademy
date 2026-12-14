using System.Text.Json;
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

        app.MapGet("/development/orders/recent/{productId:int}/{quantity:int}", async (
            int productId, int quantity, OrderStatusStore orders, CancellationToken ct) =>
            await orders.FindLatestAsync(productId, quantity, ct) is { } order
                ? Results.Ok(order)
                : Results.NotFound());

        app.MapPost("/development/orders/replay/{productId:int}/{quantity:int}", async (
            int productId, int quantity, OrderStatusStore orders, IConnection connection, CancellationToken ct) =>
        {
            var order = await orders.FindLatestAsync(productId, quantity, ct);
            if (order is null)
            {
                return Results.NotFound();
            }

            // Same business ID, even though RabbitMQ assigns a different delivery tag.
            var options = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
            await using var channel = await connection.CreateChannelAsync(options, ct);
            await channel.BasicPublishAsync(exchange: "", routingKey: "order-placed", mandatory: true,
                basicProperties: new BasicProperties { ContentType = "application/json", Persistent = true },
                body: JsonSerializer.SerializeToUtf8Bytes(new { order.OrderId, order.ProductId, order.Quantity },
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)), cancellationToken: ct);
            return Results.Accepted();
        });
    }
}
