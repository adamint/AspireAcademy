using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var paymentsKey = builder.AddParameter("payments-key", secret: true);
var reportingDsn = builder.AddParameter("reporting-dsn", secret: true);
builder.AddConnectionString("reporting", ReferenceExpression.Create($"{reportingDsn}"));
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent)
    .WithPgWeb();
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");
var messaging = builder.AddRabbitMQ("messaging");
var shipping = builder.AddExternalService("shipping",
    builder.Configuration["Shipping:Url"] ?? "https://shipping.example/");

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithEndpoint("http", endpoint => endpoint.Port = 5310)
    .WithHttpEndpoint(name: "diagnostics")
    .WithHttpHealthCheck("/health")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithReference(shipping)
    .WithEnvironment("ConnectionStrings__reporting", reportingDsn)
    .WithEnvironment("Payments__ApiKey", paymentsKey);

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName);

builder.AddDotnetProject("worker", "../Bazaar.Worker/Bazaar.Worker.csproj")
    .WithReference(messaging)
    .WaitFor(messaging);

builder.Build().Run();
