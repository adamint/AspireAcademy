var builder = DistributedApplication.CreateBuilder(args);

builder.AddDockerComposeEnvironment("compose");

var postgres = (builder.ExecutionContext.IsRunMode
        ? builder.AddPostgres("postgres", password: builder.AddParameter("catalog-password", secret: true))
        : builder.AddPostgres("postgres"))
    .WithDataVolume();
if (builder.ExecutionContext.IsRunMode)
{
    postgres.WithPgWeb();
}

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
    .WaitFor(api);

if (builder.ExecutionContext.IsRunMode)
{
    web.WithEnvironment("Store__Name", builder.AddParameter("store-name"));
}

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithDeploymentBroker(messaging)
    .WaitFor(messaging);

builder.Build().Run();
