using System.Net;
using System.Net.Http.Json;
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

    [Fact]
    public async Task ProductListIncludesSeededProduct()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("api", timeout.Token);

        using var api = fixture.App.CreateHttpClient("api");
        var products = await api.GetFromJsonAsync<Product[]>("/products", timeout.Token);

        Assert.NotNull(products);
        Assert.Contains(products, product => product.Id == 1 && product.Name == "Walnut desk organizer");
    }

    [Fact]
    public async Task MissingProductReturnsNotFound()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("api", timeout.Token);

        using var api = fixture.App.CreateHttpClient("api");
        using var response = await api.GetAsync("/products/999999", timeout.Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed record Product(int Id, string Name, decimal Price);
}
