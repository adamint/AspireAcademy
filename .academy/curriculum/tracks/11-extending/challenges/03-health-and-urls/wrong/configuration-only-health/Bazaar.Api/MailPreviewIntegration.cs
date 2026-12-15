using Microsoft.Extensions.Diagnostics.HealthChecks;

static class MailPreviewIntegration
{
    public static void AddMailPreviewClient(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<MailPreviewClient>(_ => new(builder.Configuration.GetConnectionString("mail")));
        builder.Services.AddKeyedSingleton<IHealthCheck>(MailPreviewClient.HealthCheckName,
            (_, _) => new ConfigurationHealthCheck(builder.Configuration.GetConnectionString("mail")));
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(MailPreviewClient.ActivitySourceName));
    }

    private sealed class ConfigurationHealthCheck(string? connectionString) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
            Task.FromResult(Uri.TryCreate(connectionString, UriKind.Absolute, out var address) && address.Scheme == "smtp"
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("An SMTP address is not configured."));
    }
}
