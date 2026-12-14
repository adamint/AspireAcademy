using Microsoft.AspNetCore.Mvc;
using StackExchange.Redis;

static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    public static void MapAcademyFixtures(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapCatalogMaintenance();

            app.MapPut("/development/catalog/{id:int}/price", async (
                int id, PriceChange change, [FromServices] ProductStore store, IConnectionMultiplexer redis,
                CancellationToken ct) =>
            {
                if (!await store.SetPriceAsync(id, change.Price, ct))
                {
                    return Results.NotFound();
                }

                await redis.GetDatabase().StringSetAsync("academy:unrelated", "keep");
                return Results.NoContent();
            });

            app.MapGet("/development/cache/unrelated", async (IConnectionMultiplexer redis) => new
            {
                exists = await redis.GetDatabase().KeyExistsAsync("academy:unrelated")
            });
        }
    }

    private sealed record PriceChange(decimal Price);
}
