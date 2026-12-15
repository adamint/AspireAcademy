using StackExchange.Redis;

static class CatalogMaintenance
{
    public static void MapCatalogMaintenance(this WebApplication app) =>
        app.MapPost("/admin/catalog/clear-cache", async (IConnectionMultiplexer cache) =>
        {
            var db = cache.GetDatabase();
            var server = cache.GetServer(cache.GetEndPoints()[0]);
            await foreach (var key in server.KeysAsync(database: db.Database))
            {
                await db.KeyDeleteAsync(key);
            }
            return Results.NoContent();
        });
}
