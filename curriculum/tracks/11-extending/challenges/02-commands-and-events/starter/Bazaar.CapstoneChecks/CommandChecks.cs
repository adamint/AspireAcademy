using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

public sealed partial class CommandChecks
{
    private static async Task<DistributedApplication> BuildAsync(IHttpClientFactory? http = null)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Bazaar_AppHost>(
            [], (options, _) => options.DisableDashboard = true);
        if (http is not null)
        {
            builder.Services.Replace(ServiceDescriptor.Singleton(http));
        }
        return await builder.BuildAsync();
    }

    private static IResourceWithEndpoints AllocateMailEndpoint(DistributedApplication app)
    {
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var mail = Assert.IsAssignableFrom<IResourceWithEndpoints>(
            Assert.Single(model.Resources, resource => resource.Name == "mail"));
        var endpoint = Assert.Single(mail.Annotations.OfType<EndpointAnnotation>(), ep => ep.Name == "http");
        endpoint.AllocatedEndpoint = new AllocatedEndpoint(endpoint, "127.0.0.1", 38205);
        return mail;
    }

    private static ResourceCommandAnnotation ClearInbox(IResource mail) =>
        Assert.Single(mail.Annotations.OfType<ResourceCommandAnnotation>(), item => item.Name == "clear-inbox");

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.MethodNotAllowed, false)]
    public async Task ClearInboxSendsDeleteAndReportsTheResponse(HttpStatusCode status, bool expectedSuccess)
    {
        using var http = new InboxHttp(status);
        await using var app = await BuildAsync(http);
        var mail = AllocateMailEndpoint(app);
        var command = ClearInbox(mail);
        Assert.Equal("Clear inbox", command.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(command.ConfirmationMessage), "Set a confirmation prompt.");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await command.ExecuteCommand(new ExecuteCommandContext
        {
            Services = app.Services,
            ResourceName = mail.Name,
            CancellationToken = timeout.Token,
            Logger = NullLogger.Instance,
            Arguments = new InteractionInputCollection([])
        });

        Assert.Equal(HttpMethod.Delete, http.Method);
        Assert.Equal(new Uri(new Uri(mail.GetEndpoint("http").Url), "/api/v1/messages"), http.RequestUri);
        Assert.Equal(expectedSuccess, result.Success);
    }

    [Fact]
    public async Task AllocationLogsTheAssignedAddressOnMail()
    {
        using var http = new InboxHttp(HttpStatusCode.OK);
        await using var app = await BuildAsync(http);
        var mail = AllocateMailEndpoint(app);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await app.Services.GetRequiredService<IDistributedApplicationEventing>()
            .PublishResourceEndpointsAllocatedAsync(new(mail, app.Services), timeout.Token);
        Assert.Null(http.Method);
        var logs = app.Services.GetRequiredService<ResourceLoggerService>();
        var expectedUrl = mail.GetEndpoint("http").Url;
        try
        {
            await foreach (var batch in logs.WatchAsync(mail).WithCancellation(timeout.Token))
            {
                if (batch.Any(line => line.Content.Contains(expectedUrl, StringComparison.Ordinal)))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
        }
        Assert.Fail($"Allocation did not log {expectedUrl} on the mail resource.");
    }

    private sealed class InboxHttp(HttpStatusCode status) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpMethod? Method { get; private set; }
        public Uri? RequestUri { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
