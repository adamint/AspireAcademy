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
        var product = Assert.Single(products, product => product.Id == 1);
        Assert.Equal("Walnut desk organizer", product.Name);
        Assert.Equal(34.00m, product.Price);
    }

    [Fact]
    public async Task MissingProductReturnsAnError()
    {
        using var api = fixture.App.CreateHttpClient("api");
        using var response = await api.GetAsync("/products/999999");

        Assert.False(response.IsSuccessStatusCode);
    }

    private sealed record Product(int Id, string Name, decimal Price);
}
