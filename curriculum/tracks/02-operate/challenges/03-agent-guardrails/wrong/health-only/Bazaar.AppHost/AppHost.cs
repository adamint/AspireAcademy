var builder = DistributedApplication.CreateBuilder(args);

var storeName = builder.AddParameter("store-name");
var catalogRegion = builder.AddParameter("catalog-region");
var operatorToken = builder.AddParameter("catalog-operator-token", secret: true);

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithEnvironment("Catalog__Region", catalogRegion)
    .WithHttpHealthCheck("/health")
    .WithEnvironment("Catalog__OperatorToken", operatorToken)
    .ExcludeFromMcp();

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("Store__Name", storeName)
    .WithHttpCommand("/health", "Probe catalog", commandName: "probe-catalog",
        commandOptions: new() { Method = HttpMethod.Get });

builder.Build().Run();
