using Microsoft.AspNetCore.Mvc;

static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    public static void MapAcademyFixtures(this WebApplication app, Product[]? products = null)
    {
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        app.MapPut("/development/catalog/{id:int}/price", async (
            int id, PriceChange change, [FromServices] ProductStore store, CancellationToken ct) =>
            await store.SetPriceAsync(id, change.Price, ct) ? Results.NoContent() : Results.NotFound());
    }

    private sealed record PriceChange(decimal Price);
}
