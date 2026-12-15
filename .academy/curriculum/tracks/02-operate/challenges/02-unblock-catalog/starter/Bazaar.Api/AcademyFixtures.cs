using Microsoft.Extensions.Diagnostics.HealthChecks;

// The grader owns this startup check and route.
public static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment())
        {
            builder.Services.AddHealthChecks().AddCheck("catalog-region", () =>
                string.IsNullOrWhiteSpace(builder.Configuration["Catalog:Region"])
                    ? HealthCheckResult.Unhealthy("Catalog:Region is required.")
                    : HealthCheckResult.Healthy());
        }
    }

    internal static WebApplication MapAcademyFixtures(this WebApplication app, Product[] products)
    {
        if (app.Environment.IsDevelopment())
        {
            var region = app.Configuration["Catalog:Region"];
            if (string.IsNullOrWhiteSpace(region))
            {
                app.Logger.LogWarning("Catalog is not ready: missing configuration key {ConfigKey}", "Catalog:Region");
            }

            app.MapGet("/development/catalog-region", () => Results.Ok(new { region }));
        }

        return app;
    }
}
