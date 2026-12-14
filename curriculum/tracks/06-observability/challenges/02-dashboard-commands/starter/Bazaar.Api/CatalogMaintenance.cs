using Microsoft.AspNetCore.OutputCaching;

static class CatalogMaintenance
{
    public static void MapCatalogMaintenance(this WebApplication app) =>
        app.MapPost("/admin/catalog/clear-cache", async (IOutputCacheStore cache, CancellationToken ct) =>
        {
            var tag = app.Configuration["CatalogMaintenance:EvictionTag"];
            if (string.IsNullOrWhiteSpace(tag))
            {
                app.Logger.LogWarning("Catalog cache clear skipped: {Setting} is empty", "CatalogMaintenance:EvictionTag");
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            await cache.EvictByTagAsync(tag, ct);
            app.Logger.LogInformation("Evicted cached responses tagged {CacheTag}", tag);
            return Results.NoContent();
        });
}
