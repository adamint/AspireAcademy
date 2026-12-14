using Microsoft.Extensions.Diagnostics.HealthChecks;

static class MailPreviewIntegration
{
    public static void AddMailPreviewClient(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<MailPreviewClient>(_ => new(builder.Configuration.GetConnectionString("mail")));
        builder.Services.AddKeyedSingleton<IHealthCheck>(MailPreviewClient.HealthCheckName,
            (services, _) => services.GetRequiredService<MailPreviewClient>());
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(MailPreviewClient.ActivitySourceName));
    }
}
