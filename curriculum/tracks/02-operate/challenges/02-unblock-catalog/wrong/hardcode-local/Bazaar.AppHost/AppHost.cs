var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var catalogRegion = builder.AddParameter("catalog-region", "local");

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithEnvironment("Catalog__Region", catalogRegion)
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

builder.Build().Run();
