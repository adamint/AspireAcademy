using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var paymentsKey = builder.AddParameter("payments-key", secret: true).AsOptional();
var reportingDsn = builder.AddParameter("reporting-dsn", secret: true).AsOptional();
var reporting = builder.AddConnectionString("reporting", ReferenceExpression.Create($"{reportingDsn}"));
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume();
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");
var messaging = builder.AddRabbitMQ("messaging");
var shipping = builder.AddExternalService("shipping",
    builder.Configuration["Parameters:shipping-url"] ?? "https://shipping.example/v1/");

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithEndpoint("http", endpoint => endpoint.Port = 5310, createIfNotExists: false)
    .WithHttpEndpoint(name: "diagnostics")
    .WithEndpoint("diagnostics", endpoint => endpoint.ExcludeReferenceEndpoint = true, createIfNotExists: false)
    .WithHttpHealthCheck("/health")
    .WithReference(catalogdb)
    .WaitFor(catalogdb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithReference(shipping)
    .WithReference(reporting, optional: true)
    .WithEnvironment("Payments__ApiKey", paymentsKey);

if (builder.Environment.EnvironmentName == "Staging")
{
    api.WithEnvironment("ConnectionStrings__catalogdb",
        ReferenceExpression.Create($"{catalogdb};Database=bazaar_staging"));
}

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

builder.Build().Run();
