var builder = DistributedApplication.CreateBuilder(args);

builder.AddDockerComposeEnvironment("compose");

var storeName = builder.AddParameter("store-name");
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithPgWeb();
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");
var messaging = builder.AddRabbitMQ("messaging");

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpEndpoint(name: "debug", targetPort: 9000)
    .WithEndpoint("debug", endpoint => endpoint.IsExternal = true)
    .WithHttpHealthCheck("/health")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithReference(messaging)
    .WaitFor(messaging);

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithDeploymentBroker(messaging)
    .WaitFor(messaging);

builder.Build().Run();
