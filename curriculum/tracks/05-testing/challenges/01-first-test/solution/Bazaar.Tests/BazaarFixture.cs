using Aspire.Hosting;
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
        using var startup = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var builder = await DistributedApplicationTestingBuilder
            .CreateAsync<Program>(
                ["--Bazaar:PersistCatalog=false", .. args], startup.Token);
        DistributedApplication? app = null;
        try
        {
            app = await builder.BuildAsync(startup.Token);
            await app.StartAsync(startup.Token);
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
