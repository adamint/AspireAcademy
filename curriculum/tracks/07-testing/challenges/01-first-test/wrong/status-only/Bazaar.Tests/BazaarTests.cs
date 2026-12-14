using System.Net;
using Aspire.Hosting.Testing;
using Xunit;

public sealed partial class BazaarTests(BazaarFixture fixture) : IClassFixture<BazaarFixture>
{
    [Fact]
    public async Task HomePageReturnsOk()
    {
        using var web = fixture.App.CreateHttpClient("web");
        using var response = await web.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
