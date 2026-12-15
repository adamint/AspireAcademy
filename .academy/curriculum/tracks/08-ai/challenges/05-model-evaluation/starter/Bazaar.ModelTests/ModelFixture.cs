using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Xunit;

public sealed class ModelFixture : IAsyncLifetime
{
    private IDistributedApplicationTestingBuilder? appOwner;
    public HttpClient Api { get; private set; } = null!;
    public HttpClient Model { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        // Disposing the testing builder also disposes the running AppHost.
        var builder = appOwner = await DistributedApplicationTestingBuilder.CreateAsync<Program>(
            ["--Parameters:model-key=fixture-test-key"], limit.Token);
        try
        {
            var catalog = builder.Resources.Single(r => r.Name == "postgres");
            foreach (var annotation in catalog.Annotations.OfType<ContainerMountAnnotation>().ToArray())
                catalog.Annotations.Remove(annotation);
            foreach (var unrelated in builder.Resources.Where(r => r.Name is "web" or "worker").ToArray())
                builder.Resources.Remove(unrelated);

            var app = await builder.BuildAsync(limit.Token);
            await app.StartAsync(limit.Token);
            await app.ResourceNotifications.WaitForResourceHealthyAsync("api", limit.Token);
            Api = app.CreateHttpClient("api");
            Model = app.CreateHttpClient("fake-model");
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        Api?.Dispose();
        Model?.Dispose();
        if (Interlocked.Exchange(ref appOwner, null) is { } builder)
            await builder.DisposeAsync();
    }
}
