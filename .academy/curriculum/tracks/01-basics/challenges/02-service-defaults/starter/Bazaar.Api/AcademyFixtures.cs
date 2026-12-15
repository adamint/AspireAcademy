using Microsoft.Extensions.Diagnostics.HealthChecks;

// The grader owns the checks and routes in this file. Leave it unchanged.
public static class AcademyFixtures
{
    public static void AddAcademyFixtures(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment())
        {
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddHealthChecks().AddCheck<CatalogReadiness>("catalog");
        }
    }

    internal static WebApplication MapAcademyFixtures(this WebApplication app, Product[] products) => app;
}

sealed class CatalogReadiness(IHttpContextAccessor context) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext checkContext, CancellationToken cancellationToken)
    {
        // Simulate a failure for this request without changing what the AppHost's probe sees.
        var simulateFailure = context.HttpContext?.Request.Query["simulate-not-ready"].ToString() == "1";
        return Task.FromResult(simulateFailure
            ? HealthCheckResult.Unhealthy("The catalog is not ready.")
            : HealthCheckResult.Healthy());
    }
}
