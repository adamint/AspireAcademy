using System.Reflection;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Xunit;

public sealed class StorefrontTests
{
    [Fact]
    public async Task DevelopmentKeepsTheDefaultLabel()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        using var builder = await CreateBuilderAsync("https", ct);
        await CheckProfileAsync(builder, "https", "Development", ct);
        Assert.Equal("Bazaar", builder.Configuration["Parameters:store-name"]);
    }

    [Fact]
    public async Task StagingServesTheOverrideAndPostgresCatalog()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = timeout.Token;
        using var builder = await CreateBuilderAsync("staging", ct);
        await CheckProfileAsync(builder, "staging", "Staging", ct);
        var postgres = builder.Resources.Single(resource => resource.Name == "postgres");
        // Use fresh storage so neither the test nor a learner's catalog changes affect the other.
        foreach (var volume in postgres.Annotations.OfType<ContainerMountAnnotation>()
                     .Where(mount => mount.Type == ContainerMountType.Volume && !string.IsNullOrEmpty(mount.Source)).ToArray())
        {
            postgres.Annotations.Remove(volume);
        }

        await using var app = await builder.BuildAsync(ct);
        await app.StartAsync(ct);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("api", WaitBehavior.StopOnResourceUnavailable, ct);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("web", WaitBehavior.StopOnResourceUnavailable, ct);
        using var client = app.CreateHttpClient("web", "http");
        var page = await client.GetStringAsync("/", ct);
        Assert.Contains("<h1>Bazaar Staging</h1>", page);
        Assert.Contains("Cast iron skillet", page);
    }

    private static Task<IDistributedApplicationTestingBuilder> CreateBuilderAsync(string profile, CancellationToken ct)
    {
        var entryPoint = Assembly.Load("Bazaar.AppHost").EntryPoint!.DeclaringType!;
        return DistributedApplicationTestingBuilder.CreateAsync(
            entryPoint,
            [$"DOTNET_LAUNCH_PROFILE={profile}", "Parameters:payments-key=", "Parameters:reporting-dsn="],
            ct);
    }

    private static async Task CheckProfileAsync(IDistributedApplicationTestingBuilder builder, string profile,
        string expectedEnvironment, CancellationToken ct)
    {
        Assert.Equal(expectedEnvironment, builder.Environment.EnvironmentName);
        using var launchSettings = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(builder.AppHostDirectory, "Properties", "launchSettings.json"), ct));
        var profiles = launchSettings.RootElement.GetProperty("profiles");
        Assert.True(profiles.TryGetProperty(profile, out var settings), $"Missing AppHost launch profile '{profile}'.");
        Assert.Equal("Project", settings.GetProperty("commandName").GetString());
        Assert.Contains(settings.GetProperty("applicationUrl").GetString()!.Split(';'),
            url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        var variables = settings.GetProperty("environmentVariables");
        Assert.Equal(expectedEnvironment, variables.GetProperty("DOTNET_ENVIRONMENT").GetString());
        Assert.Equal(expectedEnvironment, variables.GetProperty("ASPNETCORE_ENVIRONMENT").GetString());
        Assert.StartsWith("https://", variables.GetProperty("ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL").GetString());
        Assert.StartsWith("https://", variables.GetProperty("ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL").GetString());
    }
}
