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
    }

    private sealed record PriceChange(decimal Price);
}
