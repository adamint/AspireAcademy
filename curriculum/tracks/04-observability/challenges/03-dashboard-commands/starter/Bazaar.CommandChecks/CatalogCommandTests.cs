using System.Net;
using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Testing;
using StackExchange.Redis;
using Xunit;

public sealed class CatalogCommandTests
{
    private const string CommandName = "clear-catalog-cache";

    [Fact]
    public async Task ClearsOnlyTheCachedCatalog()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Program>(
            ["Parameters:store-name=Bazaar"], (options, _) => options.DisableDashboard = true, ct);
        var apiResource = builder.Resources.Single(resource => resource.Name == "api");
        Assert.Contains(apiResource.Annotations.OfType<ResourceCommandAnnotation>(), command => command.Name == CommandName);
        var apiProject = ((DotnetProjectResource)apiResource).GetProjectMetadata().ProjectPath;
        builder.AddExecutable("api-production", "dotnet", Path.GetDirectoryName(apiProject)!,
                "run", "--project", apiProject, "--no-build", "--no-launch-profile")
            .WithHttpEndpoint(name: "http", env: "ASPNETCORE_HTTP_PORTS")
            .WithReference(builder.CreateResourceBuilder<IResourceWithConnectionString>("catalogdb"))
            .WithReference(builder.CreateResourceBuilder<IResourceWithConnectionString>("cache"))
            .WithReference(builder.CreateResourceBuilder<IResourceWithConnectionString>("messaging"))
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Production")
            .WithEnvironment("DOTNET_ENVIRONMENT", "Production")
            .WithHttpHealthCheck("/products/5")
            .WaitFor(builder.CreateResourceBuilder(apiResource));
        foreach (var container in builder.Resources.OfType<ContainerResource>())
        {
            foreach (var annotation in container.Annotations.Where(annotation =>
                annotation is ContainerLifetimeAnnotation ||
                annotation is ContainerMountAnnotation { Type: ContainerMountType.Volume }).ToArray())
            {
                container.Annotations.Remove(annotation);
            }
            container.Annotations.Add(new ContainerLifetimeAnnotation { Lifetime = ContainerLifetime.Session });
        }

        await using var app = await builder.BuildAsync(ct);
        await app.StartAsync(ct);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("api", ct);
        using var api = app.CreateHttpClient("api", "http");
        var cacheConnection = await app.GetConnectionStringAsync("cache", ct)
            ?? throw new InvalidOperationException("No connection string for cache.");
        await using var redis = await ConnectionMultiplexer.ConnectAsync(cacheConnection);
        var db = redis.GetDatabase();
        var sentinel = $"academy:unrelated:{Guid.NewGuid():N}";
        await db.StringSetAsync(sentinel, "keep");

        Assert.Equal(42m, await ListPrice());
        using var change = await api.PutAsJsonAsync("/development/catalog/5/price", new { price = 51.25m }, ct);
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Equal(42m, await ListPrice());

        var result = await app.ResourceCommands.ExecuteCommandAsync("api", CommandName, ct);
        Assert.True(result.Success, result.Message);
        Assert.Equal(51.25m, await ListPrice());
        Assert.Equal("keep", (string?)await db.StringGetAsync(sentinel));
        Assert.Equal(51.25m, (await api.GetFromJsonAsync<Product>("/products/5", ct))!.Price);
        using var directResponse = await api.PostAsync("/admin/catalog/clear-cache", content: null, ct);
        Assert.Equal(HttpStatusCode.NoContent, directResponse.StatusCode);

        await app.ResourceNotifications.WaitForResourceHealthyAsync("api-production", ct);
        using var production = app.CreateHttpClient("api-production", "http");
        using var adminResponse = await production.PostAsync("/admin/catalog/clear-cache", content: null, ct);
        Assert.Equal(HttpStatusCode.NotFound, adminResponse.StatusCode);

        async Task<decimal> ListPrice() =>
            (await api.GetFromJsonAsync<Product[]>("/products", ct))!.Single(p => p.Id == 5).Price;
    }

    [Fact]
    public async Task DoesNotPublishTheOperatorCommand()
    {
        using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Program>(
            ["--operation", "publish"], (options, _) => options.DisableDashboard = true);
        Assert.DoesNotContain(builder.Resources.SelectMany(resource => resource.Annotations)
            .OfType<ResourceCommandAnnotation>(), command => command.Name == CommandName);
    }

    private sealed record Product(int Id, decimal Price);
}
