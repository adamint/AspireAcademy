using Microsoft.AspNetCore.OutputCaching;

static class PriceEndpoints
{
    public static void MapPriceEndpoints(this WebApplication app) =>
        app.MapPut("/products/{id:int}/price", async (int id, PriceChange change, ProductStore store,
            IOutputCacheStore cache, CancellationToken ct) =>
        {
            if (!await store.SetPriceAsync(id, change.Price, ct))
            {
                return Results.NotFound();
            }

            await cache.EvictByTagAsync("catalog", ct);
            return Results.NoContent();
        });

    private sealed record PriceChange(decimal Price);
}
