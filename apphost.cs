#:package Aspire.Hosting.AppHost@17.0.1
#:package Aspire.Hosting.Dotnet@17.0.1
#:package Aspire.Hosting.Azure.AppContainers@17.0.1
#:package Aspire.Hosting.Azure.CosmosDB@17.0.1
#:package Aspire.Hosting.JavaScript@17.0.1

using Azure.Provisioning.CosmosDB;

var builder = DistributedApplication.CreateBuilder(args);

builder.AddAzureContainerAppEnvironment("aca-env");

// Cosmos DB free tier: 1000 RU/s shared by everything in the database, and 25 GB.
// Locally it's the vNext emulator, with Data Explorer for poking at documents.
var cosmos = builder.AddAzureCosmosDB("cosmos")
    .RunAsEmulator(emulator => emulator.WithDataExplorer().WithLifetime(ContainerLifetime.Persistent))
    .ConfigureInfrastructure(infra =>
    {
        var account = infra.GetProvisionableResources().OfType<CosmosDBAccount>().Single();
        account.IsFreeTierEnabled = true;
        account.Capabilities.Clear(); // Aspire defaults to serverless, which can't use the free tier.
        var database = infra.GetProvisionableResources().OfType<CosmosDBSqlDatabase>().Single();
        database.Options = new CosmosDBCreateUpdateConfig { Throughput = 1000 };
    });
cosmos.AddCosmosDatabase("academydb", databaseName: "academy")
    .AddContainer("academy-container", "/pk", containerName: "academy");

var api = builder.AddDotnetProject("api", "./AspireAcademy.Api/AspireAcademy.Api.csproj")
    .WithReference(cosmos)
    .WaitFor(cosmos)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints()
    .PublishAsAzureContainerApp((infra, app) =>
    {
        // Scale to zero when idle. The first request after a quiet spell takes a few seconds.
        app.Template.Scale.MinReplicas = 0;
        app.Template.Scale.MaxReplicas = 1;
    });

if (builder.ExecutionContext.IsRunMode)
{
    // A stable dev key so tokens survive AppHost restarts. Never used outside your machine.
    var devJwtKey = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes($"aspire-academy-dev-{Environment.MachineName}")));
    api.WithEnvironment("Jwt__Key", devJwtKey);

    // GitHub sign-in is optional locally; set these with `aspire secret set` to try it. Dev login works without them.
    foreach (var (parameter, variable) in new[] { ("github-client-id", "GitHub__ClientId"), ("github-client-secret", "GitHub__ClientSecret") })
    {
        if (builder.Configuration[$"Parameters:{parameter}"] is { Length: > 0 })
        {
            api.WithEnvironment(variable, builder.AddParameter(parameter, secret: parameter.EndsWith("secret")));
        }
    }

    // The site deploys to Static Web Apps (see the deploy script), so it's only part of the app model locally.
    var site = builder.AddViteApp("site", "./site")
        .WithEnvironment("PUBLIC_API_URL", api.GetEndpoint("http"))
        .WithExternalHttpEndpoints();
    api.WithReference(site);
}
else
{
    api.WithEnvironment("Jwt__Key", builder.AddParameter("jwt-key", secret: true))
        .WithEnvironment("GitHub__ClientId", builder.AddParameter("github-client-id"))
        .WithEnvironment("GitHub__ClientSecret", builder.AddParameter("github-client-secret", secret: true))
        .WithEnvironment("Cors__Origins", builder.AddParameter("cors-origins"));
}

builder.Build().Run();
