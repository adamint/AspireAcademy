using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Xunit;

public sealed class StoreNameTests
{
    [Fact]
    public async Task HomePageUsesConfiguredStoreName()
    {
        const string storeName = "Harbor Market";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Program>(
            ["--Bazaar:PersistCatalog=false"], timeout.Token);
        var webResource = builder.Resources.Single(resource => resource.Name == "web");
        webResource.Annotations.Add(new EnvironmentCallbackAnnotation(
            (EnvironmentCallbackContext context) => context.EnvironmentVariables["Store__Name"] = storeName));

        await using var app = await builder.BuildAsync(timeout.Token);
        await app.StartAsync(timeout.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("web", timeout.Token);

        using var web = app.CreateHttpClient("web");
        var page = await web.GetStringAsync("/", timeout.Token);

        Assert.Contains($"<h1>{storeName}</h1>", page);
    }
}
