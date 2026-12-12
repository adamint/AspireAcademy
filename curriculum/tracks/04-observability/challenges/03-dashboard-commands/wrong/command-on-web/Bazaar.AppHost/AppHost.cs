using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = DistributedApplication.CreateBuilder(args);

builder.Services.AddHttpClient("catalog-admin", client => client.Timeout = TimeSpan.FromSeconds(10));

var storeName = builder.AddParameter("store-name");
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent)
    .WithPgWeb();
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");
var messaging = builder.AddRabbitMQ("messaging");

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithReference(messaging)
    .WaitFor(messaging);

var web = builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

if (builder.ExecutionContext.IsRunMode)
{
    api.WithUrlForEndpoint("http", url =>
    {
        url.DisplayText = "Catalog JSON";
        url.Url = "/products";
    });

    web.WithCommand("clear-catalog-cache", "Clear catalog cache", async context =>
    {
        var http = context.Services.GetRequiredService<IHttpClientFactory>().CreateClient("catalog-admin");
        var url = new Uri(new Uri(api.GetEndpoint("http").Url), "/admin/catalog/clear-cache");
        using var response = await http.PostAsync(url, content: null, context.CancellationToken);
        return response.IsSuccessStatusCode
            ? CommandResults.Success("Catalog cache cleared.")
            : CommandResults.Failure($"API returned {(int)response.StatusCode}.");
    }, new CommandOptions
    {
        UpdateState = context => context.ResourceSnapshot.HealthStatus == HealthStatus.Healthy
            ? ResourceCommandState.Enabled
            : ResourceCommandState.Disabled
    });
}

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(messaging)
    .WaitFor(messaging);

builder.Build().Run();
