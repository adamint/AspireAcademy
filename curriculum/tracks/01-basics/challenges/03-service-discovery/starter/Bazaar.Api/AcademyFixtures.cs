// The grader owns the checks and routes in this file. Leave it unchanged.
public static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    internal static WebApplication MapAcademyFixtures(this WebApplication app, Product[] products)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapPost("/_academy/rename-first-product", (RenameProduct update) =>
            {
                products[0] = products[0] with { Name = update.Name };
                return Results.NoContent();
            });
        }

        return app;
    }

    private sealed record RenameProduct(string Name);
}
