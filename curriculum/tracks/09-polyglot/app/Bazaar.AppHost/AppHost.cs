var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume();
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

if (builder.ExecutionContext.IsRunMode)
{
    var seed = builder.AddDotnetProject("catalog-seed", "../Bazaar.CatalogSeed/Bazaar.CatalogSeed.csproj")
        .WithReference(catalogdb)
        .WaitFor(catalogdb);
    api.WithEnvironment("Catalog__SeedExternally", "true")
        .WaitForCompletion(seed);
}

builder.AddRecommendations(api);

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithReference(messaging)
    .WaitFor(messaging);

builder.AddViteApp("storefront", "../Bazaar.Storefront")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
