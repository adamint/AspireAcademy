using Aspire.Hosting.Testing;
using Xunit;

public sealed class BazaarTests(BazaarFixture fixture) : IClassFixture<BazaarFixture>
{
    [Fact]
    public async Task HomePageShowsSeededProduct()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("web", timeout.Token);

        using var web = fixture.App.CreateHttpClient("web");
        var page = await web.GetStringAsync("/", timeout.Token);

        Assert.Contains("Walnut desk organizer", page);
    }
}
