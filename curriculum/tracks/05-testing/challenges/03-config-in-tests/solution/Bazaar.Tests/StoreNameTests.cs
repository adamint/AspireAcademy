using Aspire.Hosting.Testing;
using Xunit;

public sealed class StoreNameTests
{
    [Fact]
    public async Task HomePageUsesConfiguredStoreName()
    {
        const string storeName = "Harbor Market";
        await using var app = await BazaarFixture.StartAsync($"--Parameters:store-name={storeName}");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await app.ResourceNotifications.WaitForResourceHealthyAsync("web", timeout.Token);

        using var web = app.CreateHttpClient("web");
        var page = await web.GetStringAsync("/", timeout.Token);

        Assert.Contains($"<h1>{storeName}</h1>", page);
    }
}
