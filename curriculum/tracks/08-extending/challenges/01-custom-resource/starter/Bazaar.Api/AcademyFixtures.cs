using System.Net.Mail;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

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

        app.MapPost("/dev/preview-order-email", SendOrderPreviewAsync);
    }

    private static async Task<IResult> SendOrderPreviewAsync(IConfiguration configuration, CancellationToken ct)
    {
        if (!Uri.TryCreate(configuration.GetConnectionString("mail"), UriKind.Absolute, out var smtp) ||
            smtp.Scheme != "smtp" || !smtp.IsLoopback || smtp.Port <= 0)
        {
            return Results.Problem("The preview needs a local SMTP endpoint in ConnectionStrings:mail.", statusCode: 503);
        }

        using var client = new SmtpClient(smtp.IdnHost, smtp.Port);
        using var message = new MailMessage(
            "orders@bazaar.test", "buyer@bazaar.test", "Bazaar order preview",
            "Thanks for your order! This message stays in the local preview inbox.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            await client.SendMailAsync(message, timeout.Token);
            return Results.Accepted();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is SmtpException or OperationCanceledException)
        {
            return Results.Problem("The preview could not reach the local SMTP inbox.", statusCode: 503);
        }
    }

    private sealed record PriceChange(decimal Price);
}
