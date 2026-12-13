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

        var catalogUnavailable = 0;
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/products" &&
                Volatile.Read(ref catalogUnavailable) != 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            await next(context);
        });

        app.MapPut("/development/catalog/{id:int}/price", async (
            int id, PriceChange change, [FromServices] ProductStore store, CancellationToken ct) =>
            await store.SetPriceAsync(id, change.Price, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPost("/development/catalog/unavailable", async (IOutputCacheStore cache, CancellationToken ct) =>
        {
            Volatile.Write(ref catalogUnavailable, 1);
            // Drop the warm response so output caching can't mask the simulated outage.
            await cache.EvictByTagAsync("catalog", ct);
            return Results.NoContent();
        });
    }

    private sealed record PriceChange(decimal Price);
}
