using System.Net;
using System.Net.Http.Json;
using Xunit;

public sealed class ModelTests(ModelFixture fixture) : IClassFixture<ModelFixture>
{
    [Theory]
    [InlineData("Walnut desk organizer")]
    [InlineData("Brass desk lamp")]
    [InlineData("Cast iron skillet")]
    public async Task AssistantReturnsOk(string text)
    {
        using var response = await fixture.Api.PostAsJsonAsync("/assistant/products", new { text });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
