using System.Net;
using System.Net.Http.Json;
using Aspire.Hosting.Testing;
using Xunit;

public sealed partial class BazaarTests
{
    [Fact]
    public async Task ProductListIncludesSeededProduct()
    {
        using var api = fixture.App.CreateHttpClient("api");
        var products = await api.GetFromJsonAsync<Product[]>("/products");

        Assert.NotNull(products);
        Assert.Contains(products, product => product.Id == 1 && product.Name == "Walnut desk organizer");
    }

    [Fact]
    public async Task MissingProductReturnsNotFound()
    {
        using var api = fixture.App.CreateHttpClient("api");
        using var response = await api.GetAsync("/products/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed record Product(int Id, string Name, decimal Price);
}
