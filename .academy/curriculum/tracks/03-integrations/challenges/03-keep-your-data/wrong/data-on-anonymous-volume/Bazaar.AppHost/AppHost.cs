var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    // The expected mount exists, but PostgreSQL actually writes to an anonymous volume.
    .WithEnvironment("PGDATA", "/var/lib/bazaar-postgres")
    .WithVolume(target: "/var/lib/bazaar-postgres");
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithReference(cache)
    .WaitFor(cache);

if (builder.ExecutionContext.IsRunMode)
{
    var seed = builder.AddDotnetProject("catalog-seed", "../Bazaar.CatalogSeed/Bazaar.CatalogSeed.csproj")
        .WithReference(catalogdb)
        .WaitFor(catalogdb);
    api.WithEnvironment("Catalog__SeedExternally", "true")
        .WaitForCompletion(seed);
}

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

builder.Build().Run();
