// The grader owns the checks and routes in this file. Leave it unchanged.
public static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    internal static WebApplication MapAcademyFixtures(this WebApplication app, Product[] products)
    {
        if (app.Environment.IsDevelopment())
        {
            var catalogRemoved = 0;
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/products") && Volatile.Read(ref catalogRemoved) == 1)
                {
                    context.Response.StatusCode = StatusCodes.Status410Gone;
                    return;
                }

                await next(context);
            });

            app.MapPost("/_academy/remove-catalog", () =>
            {
                Interlocked.Exchange(ref catalogRemoved, 1);
                return Results.NoContent();
            });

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
