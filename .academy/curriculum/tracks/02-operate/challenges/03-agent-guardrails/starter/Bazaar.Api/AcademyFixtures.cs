// The grader owns this request counter.
public static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder) { }

    internal static WebApplication MapAcademyFixtures(this WebApplication app, Product[] products)
    {
        if (app.Environment.IsDevelopment())
        {
            var requests = 0;
            app.Use(async (context, next) =>
            {
                if (HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/products")
                {
                    Interlocked.Increment(ref requests);
                }

                await next(context);
            });

            app.MapGet("/development/catalog-probe-count", () => Results.Ok(new { requests = Volatile.Read(ref requests) }));
        }

        return app;
    }
}
