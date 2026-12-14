using Microsoft.AspNetCore.Diagnostics.HealthChecks;

static class CatalogHealth
{
    public static void MapCatalogHealth(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        var processOnly = new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") };
        app.MapHealthChecks("/alive", processOnly);
        app.MapHealthChecks("/health", processOnly);
    }
}
