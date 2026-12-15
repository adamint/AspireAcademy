var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WaitForCompletion(api);

builder.Build().Run();
