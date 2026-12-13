using Aspire.Hosting.Testing;
using Xunit;

public sealed partial class BazaarTests
{
    [Fact]
    public async Task HomePageUsesDefaultStoreName()
    {
        using var web = fixture.App.CreateHttpClient("web");
        var page = await web.GetStringAsync("/");

        Assert.Contains("<h1>Bazaar</h1>", page);
    }
}
