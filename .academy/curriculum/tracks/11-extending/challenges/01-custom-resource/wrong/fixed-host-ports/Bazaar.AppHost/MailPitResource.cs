using Aspire.Hosting.ApplicationModel;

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
            .WithEndpoint(port: 41025, targetPort: 1025, name: "smtp")
            .WithHttpEndpoint(port: 48025, targetPort: 8025, name: "http");
}
