// The grader owns these routes.
public static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    internal static WebApplication MapAcademyFixtures(this WebApplication app, Product[] products)
    {
        if (!app.Environment.IsDevelopment())
        {
            return app;
        }

        var catalogUnavailable = 0;
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/products" &&
                Volatile.Read(ref catalogUnavailable) != 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.RetryAfter = "0";
                return;
            }

            await next(context);
        });

        app.MapPut("/development/catalog/{id:int}/price", (int id, PriceChange change) =>
        {
            var index = Array.FindIndex(products, product => product.Id == id);
            if (index < 0)
            {
                return Results.NotFound();
            }

            products[index] = products[index] with { Price = change.Price };
            return Results.NoContent();
        });

        app.MapPost("/development/catalog/unavailable", () =>
        {
            Volatile.Write(ref catalogUnavailable, 1);
            return Results.NoContent();
        });

        return app;
    }

    private sealed record PriceChange(decimal Price);
}
