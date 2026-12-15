using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class PublishChecks
{
    [Fact]
    public async Task PreviewIsNotPartOfThePublishModel()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Bazaar_AppHost>(
            ["--operation", "publish"], (options, _) => options.DisableDashboard = true);
        await using var app = await builder.BuildAsync();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        Assert.DoesNotContain(model.Resources, resource => resource.Name == "mail");
        var api = Assert.IsAssignableFrom<IResourceWithEnvironment>(
            Assert.Single(model.Resources, resource => resource.Name == "api"));
        var context = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var variables = new Dictionary<string, object>();
        foreach (var annotation in api.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(new EnvironmentCallbackContext(context, api, variables));
        }
        Assert.DoesNotContain("ConnectionStrings__mail", variables.Keys);
    }
}
