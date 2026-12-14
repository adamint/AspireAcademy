using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Npgsql;
using RabbitMQ.Client;

static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder)
    {
        builder.Services.AddHttpClient("academy-loopback")
            .RemoveAllResilienceHandlers();
        builder.Services.AddSupplierClient("academy-supplier-control")
            .RemoveAllResilienceHandlers();
    }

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
        app.MapPost("/development/supplier/retry-sample", SampleRetrySpacingAsync);
        app.MapGet("/development/orders/count/{productId:int}/{quantity:int}", async (
            int productId, int quantity, [FromServices] NpgsqlDataSource dataSource, CancellationToken ct) =>
        {
            await using var command = dataSource.CreateCommand("""
                SELECT count(*) FROM order_status WHERE product_id = $1 AND quantity = $2
                """);
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = productId });
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = quantity });
            return Results.Ok(new { count = (long)(await command.ExecuteScalarAsync(ct))! });
        });
        app.MapPost("/development/reports/burst", async (HttpContext context, IHttpClientFactory clients,
            [FromServices] ReportBuffer buffer, CancellationToken ct) =>
        {
            using var client = LoopbackClient(context, clients);
            var accepted = 0;
            var throttled = 0;
            var validRetryAfter = 0;
            // Warm the worker first: it holds one report while the simultaneous requests fill the buffer.
            var started = Volatile.Read(ref buffer.Started);
            await SendAsync();
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(2));
            while (Volatile.Read(ref buffer.Started) == started)
            {
                await Task.Delay(10, wait.Token);
            }
            await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SendAsync()));
            return Results.Ok(new { accepted, throttled, retryAfter = throttled > 0 && validRetryAfter == throttled });

            async Task SendAsync()
            {
                using var response = await client.PostAsync("/reports", null, ct);
                if ((int)response.StatusCode == 202)
                {
                    Interlocked.Increment(ref accepted);
                }
                else if ((int)response.StatusCode == 429)
                {
                    Interlocked.Increment(ref throttled);
                    if (response.Headers.RetryAfter?.Delta is { TotalSeconds: > 0 })
                    {
                        Interlocked.Increment(ref validRetryAfter);
                    }
                }
            }
        });
        app.MapPost("/development/orders/race", async (HttpContext context, IHttpClientFactory clients, CancellationToken ct) =>
        {
            using var client = LoopbackClient(context, clients);
            var key = Guid.NewGuid().ToString();
            var replies = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/orders")
                {
                    Content = JsonContent.Create(new { productId = 2, quantity = 109 })
                };
                request.Headers.Add("Idempotency-Key", key);
                using var response = await client.SendAsync(request, ct);
                return (int)response.StatusCode == 202 ? await response.Content.ReadFromJsonAsync<OrderReply>(ct) : null;
            }));
            return Results.Ok(new
            {
                accepted = replies.Count(r => r is not null),
                distinctOrders = replies.Where(r => r is not null).Select(r => r!.OrderId).Distinct().Count()
            });
        });
    }

    private static async Task<IResult> SampleRetrySpacingAsync(HttpContext context, IHttpClientFactory clients,
        CancellationToken ct)
    {
        const int trials = 12;
        using var supplier = clients.CreateClient("academy-supplier-control");
        using var api = LoopbackClient(context, clients);
        var secondRetryGaps = new List<long>(trials);

        for (var trial = 0; trial < trials; trial++)
        {
            using var fault = await supplier.PostAsJsonAsync("/faults", new { mode = "flaky", failFirst = 2 }, ct);
            fault.EnsureSuccessStatusCode();
            using var stock = await api.GetAsync("/supplier/stock", ct);
            var stats = await supplier.GetFromJsonAsync<SupplierStats>("/faults/stats", ct);
            if (stock.IsSuccessStatusCode && stats?.TimestampsMs is [_, var firstRetry, var secondRetry])
            {
                secondRetryGaps.Add(secondRetry - firstRetry);
            }
        }

        secondRetryGaps.Sort();
        // Ignore the extremes so one scheduling spike on either end doesn't count as jitter.
        var spreadMs = secondRetryGaps.Count < 4 ? 0 : secondRetryGaps[^2] - secondRetryGaps[1];
        return Results.Ok(new { trials = secondRetryGaps.Count, spreadMs,
            jitterObserved = secondRetryGaps.Count == trials && spreadMs >= 45 });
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

    private static HttpClient LoopbackClient(HttpContext context, IHttpClientFactory clients)
    {
        var client = clients.CreateClient("academy-loopback");
        client.BaseAddress = new UriBuilder(context.Request.Scheme,
            context.Connection.LocalIpAddress!.ToString(), context.Connection.LocalPort).Uri;
        return client;
    }

    private sealed record PriceChange(decimal Price);
    private sealed record OrderReply(Guid OrderId);
    private sealed record SupplierStats(long[] TimestampsMs);
}
