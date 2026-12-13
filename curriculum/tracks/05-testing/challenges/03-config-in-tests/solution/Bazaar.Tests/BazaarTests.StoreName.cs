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

        Assert.Contains("<h1>Harbor Market</h1>", await web.GetStringAsync("/"));
    }
}
