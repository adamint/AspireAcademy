var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name", "Bazaar");
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume();
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");
var messaging = builder.AddRabbitMQ("messaging");
var supplier = builder.AddDotnetProject("supplier", "../Bazaar.Supplier/Bazaar.Supplier.csproj")
    .WithHttpHealthCheck("/health");
var migrations = builder.AddDotnetProject("migrations", "../Bazaar.Migrations/Bazaar.Migrations.csproj")
    .WithReference(catalogdb)
    .WaitFor(catalogdb);

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(catalogdb)
    .WaitForCompletion(migrations)
    .WithReference(cache)
    .WaitFor(cache)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithReference(supplier);

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(catalogdb)
    .WaitForCompletion(migrations)
    .WithReference(messaging)
    .WaitFor(messaging);

builder.Build().Run();
