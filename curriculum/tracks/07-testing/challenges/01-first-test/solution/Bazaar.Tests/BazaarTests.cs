using Aspire.Hosting.Testing;
using Xunit;

public sealed partial class BazaarTests(BazaarFixture fixture) : IClassFixture<BazaarFixture>
{
    [Fact]
    public async Task HomePageShowsSeededProduct()
    {
        using var web = fixture.App.CreateHttpClient("web");
        var page = await web.GetStringAsync("/");

        Assert.Contains("Walnut desk organizer", page);
    }
}
