using Aspire.Hosting.Testing;
using Xunit;

public sealed partial class BazaarTests
{
    [Fact]
    public async Task HomePageUsesConfiguredStoreName()
    {
        using var web = fixture.App.CreateHttpClient("web");
        Assert.Contains("<h1>Bazaar</h1>", await web.GetStringAsync("/"));

        await StoreNameTestSupport.UpdateAsync(fixture.App, "Harbor Market");
        var page = await web.GetStringAsync("/");

        Assert.Contains("<title>Harbor Market</title>", page);
    }
}
