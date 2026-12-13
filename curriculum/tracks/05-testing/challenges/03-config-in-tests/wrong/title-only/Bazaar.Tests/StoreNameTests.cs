using Aspire.Hosting.Testing;
using Xunit;

public sealed class StoreNameTests
{
    [Fact]
    public async Task HomePageUsesConfiguredStoreName()
    {
        const string storeName = "Harbor Market";
        await using var app = await BazaarFixture.StartAsync($"--Parameters:store-name={storeName}");

        using var web = app.CreateHttpClient("web");
        var page = await web.GetStringAsync("/");

        Assert.Contains($"<title>{storeName}</title>", page);
    }
}
