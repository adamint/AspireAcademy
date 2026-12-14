using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Xunit;

public sealed class BazaarFixture : IAsyncLifetime
{
    public DistributedApplication App { get; private set; } = null!;

    public async Task InitializeAsync() => App = await StartAsync();

    public async Task DisposeAsync()
    {
        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }

    public static async Task<DistributedApplication> StartAsync(params string[] args)
    {
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var builder = await DistributedApplicationTestingBuilder
            .CreateAsync<Program>(
                [.. args, "--Bazaar:PersistCatalog=false"], startup.Token);
        DistributedApplication? app = null;
        try
        {
            var postgres = builder.Resources.Single(resource => resource.Name == "postgres");
            if (postgres.Annotations.OfType<ContainerMountAnnotation>()
                    .Any(mount => mount.Type == ContainerMountType.Volume && !string.IsNullOrEmpty(mount.Source))
                || postgres.Annotations.OfType<ContainerLifetimeAnnotation>()
                    .Any(lifetime => lifetime.Lifetime == ContainerLifetime.Persistent))
            {
                throw new InvalidOperationException("Test PostgreSQL must be session-scoped and have no named data volume.");
            }

            builder.Resources.Remove(builder.Resources.Single(resource => resource.Name == "worker"));
            app = await builder.BuildAsync(startup.Token);
            await app.StartAsync(startup.Token);
            await app.ResourceNotifications.WaitForResourceHealthyAsync("web", startup.Token);
            return app;
        }
        catch
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }
            else
            {
                builder.Dispose();
            }
            throw;
        }
    }
}
