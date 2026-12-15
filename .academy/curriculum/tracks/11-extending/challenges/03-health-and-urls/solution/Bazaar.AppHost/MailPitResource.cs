using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

sealed class MailPitResource(string name) : ContainerResource(name), IResourceWithConnectionString
{
    private EndpointReference SmtpEndpoint => this.GetEndpoint("smtp");

    public ReferenceExpression ConnectionStringExpression =>
        ReferenceExpression.Create(
            $"smtp://{SmtpEndpoint.Property(EndpointProperty.Host)}:{SmtpEndpoint.Property(EndpointProperty.Port)}");
}

static class MailPitExtensions
{
    public static IResourceBuilder<MailPitResource> AddMailPit(
        this IDistributedApplicationBuilder builder, [ResourceName] string name) =>
        builder.AddResource(new MailPitResource(name))
            .WithImage("axllent/mailpit", "v1.27.4")
            .WithEndpoint(targetPort: 1025, name: "smtp")
            .WithHttpEndpoint(targetPort: 8025, name: "http")
            .WithHttpHealthCheck("/readyz", endpointName: "http")
            .WithUrlForEndpoint("http", url => url.DisplayText = "Preview inbox")
            .WithEnvironment("MP_MAX_MESSAGES", "50")
            .WithHttpCommand(
                path: "/api/v1/messages",
                displayName: "Clear inbox",
                endpointName: "http",
                commandName: "clear-inbox",
                commandOptions: new HttpCommandOptions
                {
                    Method = HttpMethod.Delete,
                    ConfirmationMessage = "Delete all messages in this local preview inbox?",
                    UpdateState = context =>
                        context.ResourceSnapshot.State?.Text == KnownResourceStates.Running &&
                        context.ResourceSnapshot.HealthStatus == HealthStatus.Healthy
                        ? ResourceCommandState.Enabled
                        : ResourceCommandState.Disabled
                })
            .OnResourceEndpointsAllocated(static (resource, evt, _) =>
            {
                var logger = evt.Services.GetRequiredService<ResourceLoggerService>().GetLogger(resource);
                logger.LogInformation("Preview inbox endpoint allocated: {InboxUrl}", resource.GetEndpoint("http").Url);
                return Task.CompletedTask;
            });
}
