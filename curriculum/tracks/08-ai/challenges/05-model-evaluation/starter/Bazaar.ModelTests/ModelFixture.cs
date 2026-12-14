using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Xunit;

public sealed class ModelFixture : IAsyncLifetime
{
    private DistributedApplication? app;
    public HttpClient Api { get; private set; } = null!;
    public HttpClient Model { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Program>(
            ["--Parameters:model-key=fixture-test-key"], limit.Token);
        var catalog = builder.Resources.Single(r => r.Name == "postgres");
        foreach (var annotation in catalog.Annotations.OfType<ContainerMountAnnotation>().ToArray())
            catalog.Annotations.Remove(annotation);
        foreach (var unrelated in builder.Resources.Where(r => r.Name is "web" or "worker").ToArray())
            builder.Resources.Remove(unrelated);

        app = await builder.BuildAsync(limit.Token);
        await app.StartAsync(limit.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("api", limit.Token);
        Api = app.CreateHttpClient("api");
        Model = app.CreateHttpClient("fake-model");
    }

    public async Task DisposeAsync()
    {
        Api?.Dispose();
        Model?.Dispose();
        if (app is not null) await app.DisposeAsync();
    }
}
