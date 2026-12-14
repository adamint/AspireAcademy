using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Diagnostics.HealthChecks;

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

        app.MapPost("/dev/preview-order-email", async (HttpContext http, CancellationToken ct) =>
        {
            var client = http.RequestServices.GetService<MailPreviewClient>();
            return client is not null && await client.SendAsync(ct)
                ? (IResult)Results.Accepted()
                : Results.Problem("The preview could not reach the local SMTP inbox.", statusCode: 503);
        });

        app.MapGet("/dev/preview-order-email/readiness", async (HttpContext http, CancellationToken ct) =>
        {
            var check = http.RequestServices.GetKeyedService<IHealthCheck>(MailPreviewClient.HealthCheckName);
            var result = check is null
                ? HealthCheckResult.Unhealthy("The preview health check is not registered.")
                : await check.CheckHealthAsync(new HealthCheckContext
                {
                    Registration = new HealthCheckRegistration(MailPreviewClient.HealthCheckName, check, null, null)
                }, ct);
            return Results.Json(new { status = result.Status.ToString() },
                statusCode: result.Status == HealthStatus.Healthy ? 200 : 503);
        });
    }

    private sealed record PriceChange(decimal Price);
}
