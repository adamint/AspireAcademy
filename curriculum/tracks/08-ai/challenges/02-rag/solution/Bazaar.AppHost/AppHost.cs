using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume();
var catalogdb = postgres.AddDatabase("catalogdb");
var cache = builder.AddRedis("cache");
var messaging = builder.AddRabbitMQ("messaging");
var modelKey = builder.AddParameter("model-key", secret: true);
var model = builder.AddDotnetProject("fake-model", "../Bazaar.FakeModel/Bazaar.FakeModel.csproj")
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/health")
    .WithEnvironment("FixtureKey", modelKey);
var chat = builder.AddConnectionString("chat",
    ReferenceExpression.Create($"Endpoint={model.GetEndpoint("http")}/v1;Key={modelKey};Model=bazaar-chat"));
var embeddings = builder.AddConnectionString("embeddings",
    ReferenceExpression.Create($"Endpoint={model.GetEndpoint("http")}/v1;Key={modelKey};Model=bazaar-embed"));
var vectors = builder.AddQdrant("vectors");
var ingest = builder.AddDotnetProject("ingest", "../Bazaar.Ingest/Bazaar.Ingest.csproj")
    .WithReference(embeddings)
    .WithReference(catalogdb)
    .WithReference(vectors)
    .WaitFor(model)
    .WaitFor(catalogdb)
    .WaitFor(vectors);

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(chat)
    .WithReference(embeddings)
    .WithReference(vectors)
    .WaitForCompletion(ingest)
    .WaitFor(model)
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
    ingest.WaitForCompletion(seed);
    api.WithEnvironment("Catalog__SeedExternally", "true")
        .WaitForCompletion(seed);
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
