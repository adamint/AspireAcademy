using Aspire.Hosting.ApplicationModel;

sealed class MailPitResource(string name) : ContainerResource(name), IResourceWithConnectionString
{
    private EndpointReference InboxEndpoint => this.GetEndpoint("http");

    public ReferenceExpression ConnectionStringExpression =>
        ReferenceExpression.Create(
            $"smtp://{InboxEndpoint.Property(EndpointProperty.Host)}:{InboxEndpoint.Property(EndpointProperty.Port)}");
}

static class MailPitExtensions
{
    public static IResourceBuilder<MailPitResource> AddMailPit(
        this IDistributedApplicationBuilder builder, [ResourceName] string name) =>
        builder.AddResource(new MailPitResource(name))
            .WithImage("axllent/mailpit", "v1.27.4")
            .WithEndpoint(targetPort: 1025, name: "smtp")
            .WithHttpEndpoint(targetPort: 8025, name: "http");
}
