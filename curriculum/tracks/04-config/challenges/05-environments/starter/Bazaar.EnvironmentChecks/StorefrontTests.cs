using System.Net;
using System.Reflection;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class StorefrontTests
{
    [Fact]
    public Task DevelopmentServesTheDefaultLabel() => CheckStorefront("https", "Development", "Bazaar");

    [Fact]
    public Task StagingServesTheOverride() => CheckStorefront("staging", "Staging", "Bazaar Staging");

    private static async Task CheckStorefront(string profile, string environment, string label)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var entryPoint = Assembly.Load("Bazaar.AppHost").EntryPoint!.DeclaringType!;
        using var builder = await DistributedApplicationTestingBuilder.CreateAsync(
            entryPoint,
            ["Parameters:payments-key=", "Parameters:reporting-dsn="],
            (options, host) =>
            {
                options.DisableDashboard = true;
                host.EnvironmentName = environment;
            }, ct);
        Assert.Equal(environment, builder.Environment.EnvironmentName);

        using var launchSettings = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(builder.AppHostDirectory, "Properties", "launchSettings.json"), ct));
        var profiles = launchSettings.RootElement.GetProperty("profiles");
        Assert.True(profiles.TryGetProperty(profile, out var settings), $"Missing AppHost launch profile '{profile}'.");
        Assert.Equal("Project", settings.GetProperty("commandName").GetString());
        Assert.Contains(settings.GetProperty("applicationUrl").GetString()!.Split(';'),
            url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        var variables = settings.GetProperty("environmentVariables");
        Assert.Equal(environment, variables.GetProperty("DOTNET_ENVIRONMENT").GetString());
        Assert.Equal(environment, variables.GetProperty("ASPNETCORE_ENVIRONMENT").GetString());
        Assert.StartsWith("https://", variables.GetProperty("ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL").GetString());
        Assert.StartsWith("https://", variables.GetProperty("ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL").GetString());

        await using var app = await builder.BuildAsync(ct);
        var web = builder.Resources.Single(resource => resource.Name == "web");
        var execution = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var env = new Dictionary<string, object>();
        var callbackContext = new EnvironmentCallbackContext(execution, web, env, ct);
        foreach (var annotation in web.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(callbackContext);
        }
        Assert.True(env.TryGetValue("Store__Name", out var input), "The AppHost didn't give web its store name.");
        var storeName = input switch
        {
            IValueProvider value => await value.GetValueAsync(ct),
            _ => input?.ToString()
        };
        Assert.Equal(label, storeName);

        using var factory = new WebApplicationFactory<StorefrontAssemblyMarker>();
        using var storefront = factory.WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Store:Name"] = storeName,
                ["services:api:http:0"] = "http://catalog-fixture.invalid"
            }));
            host.ConfigureServices(services =>
                services.AddHttpClient("api").ConfigurePrimaryHttpMessageHandler(() => new CatalogFixture()));
        });
        using var client = storefront.CreateClient();
        var page = await client.GetStringAsync("/", ct);
        Assert.Contains($"<h1>{label}</h1>", page);
        Assert.Contains("Fixture skillet", page);
    }

    private sealed class CatalogFixture : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(new Uri("http://catalog-fixture.invalid/products"), request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"id":5,"name":"Fixture skillet","price":49}]""",
                    System.Text.Encoding.UTF8, "application/json")
            });
        }
    }
}
