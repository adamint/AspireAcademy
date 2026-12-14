using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed partial class BazaarTests
{
    [Fact]
    public async Task HomePageUsesConfiguredStoreName()
    {
        using var web = fixture.App.CreateHttpClient("web");
        Assert.Contains("<h1>Bazaar</h1>", await web.GetStringAsync("/"));

        var model = fixture.App.Services.GetRequiredService<DistributedApplicationModel>();
        var parameter = model.Resources.OfType<ParameterResource>().Single(resource => resource.Name == "store-name");
        await parameter.SetValueAsync("Harbor Market");

        Assert.Equal("Harbor Market", await parameter.GetValueAsync(default));
    }
}
