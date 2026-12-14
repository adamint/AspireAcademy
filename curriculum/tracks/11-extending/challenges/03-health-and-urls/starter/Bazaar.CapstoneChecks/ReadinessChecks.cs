using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

public sealed partial class CommandChecks
{
    public static TheoryData<string, HealthStatus?, ResourceCommandState> CommandStates => new()
    {
        { KnownResourceStates.Running, HealthStatus.Healthy, ResourceCommandState.Enabled },
        { KnownResourceStates.Running, HealthStatus.Unhealthy, ResourceCommandState.Disabled },
        { KnownResourceStates.Running, null, ResourceCommandState.Disabled },
        { KnownResourceStates.RuntimeUnhealthy, HealthStatus.Unhealthy, ResourceCommandState.Disabled },
        { KnownResourceStates.Starting, null, ResourceCommandState.Disabled }
    };

    [Theory]
    [MemberData(nameof(CommandStates))]
    public async Task CommandIsEnabledOnlyWhenMailIsRunningAndHealthy(
        string state, HealthStatus? health, ResourceCommandState expected)
    {
        await using var app = await BuildAsync();
        var command = ClearInbox(AllocateMailEndpoint(app));
        var snapshot = new CustomResourceSnapshot
        {
            ResourceType = "MailPit",
            Properties = [],
            State = state
        }.WithHealthReports([new("readiness", health, null, null)]);

        Assert.Equal(expected, command.UpdateState(new UpdateCommandStateContext
        {
            Services = app.Services,
            ResourceSnapshot = snapshot
        }));
    }

    [Fact]
    public async Task HttpProbeUsesReadinessAndTheDashboardLinkOpensTheInbox()
    {
        using var http = new InboxHttp(HttpStatusCode.ServiceUnavailable);
        await using var app = await BuildAsync(http);
        var mail = AllocateMailEndpoint(app);
        var origin = new Uri(mail.GetEndpoint("http").Url);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await app.Services.GetRequiredService<IDistributedApplicationEventing>()
            .PublishResourceEndpointsAllocatedAsync(new(mail, app.Services), timeout.Token);

        var url = Assert.Single(mail.Annotations.OfType<ResourceUrlAnnotation>(),
            annotation => annotation.DisplayText == "Preview inbox");
        Assert.Equal("http", url.Endpoint?.EndpointName);
        Assert.Equal(new Uri(origin, "/"), new Uri(url.Url));

        var probeNames = mail.Annotations.OfType<HealthCheckAnnotation>().Select(check => check.Key).ToHashSet();
        Assert.NotEmpty(probeNames);
        var report = await app.Services.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(probe => probeNames.Contains(probe.Name), timeout.Token);

        Assert.Equal(new Uri(origin, "/readyz"), http.RequestUri);
        Assert.Equal(HealthStatus.Unhealthy, report.Status);
    }
}
