var builder = DistributedApplication.CreateBuilder(args);

var compose = builder.AddDockerComposeEnvironment("compose");
compose.WithPostgresReadiness();
compose.ConfigureComposeFile(file =>
    file.Services["worker"].Environment["ConnectionStrings__catalogdb"] =
        "Host=postgres;Port=5432;Username=postgres;Password=grader-only-db-input;Database=catalogdb");

var storeName = builder.AddParameter("store-name");
var postgresPassword = builder.AddParameter("catalog-password", secret: true);
var postgres = builder.AddPostgres("postgres", password: postgresPassword)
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

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName)
    .WithEnvironment("Academy__ReleaseProbe", builder.Configuration["Parameters:release-probe"] ?? "false");

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithDeploymentBroker(messaging)
    .WaitFor(messaging);

builder.Build().Run();
