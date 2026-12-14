#:package Aspire.Hosting.AppHost@17.0.1
#:package Aspire.Hosting.Dotnet@17.0.1
#:package Aspire.Hosting.Azure.AppContainers@17.0.1
#:package Aspire.Hosting.Azure.CosmosDB@17.0.1
#:package Aspire.Hosting.JavaScript@17.0.1

using System.Net;
using System.Net.Sockets;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.CosmosDB;

var builder = DistributedApplication.CreateBuilder(args);
var publishing = builder.ExecutionContext.IsPublishMode;
var cloudflareRanges = publishing
    ? (builder.Configuration["Parameters:cloudflare-ranges"] ?? "")
        .Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.Ordinal).ToArray()
    : [];
var deployerIp = builder.Configuration["Parameters:deployer-ip"];

if (publishing && (cloudflareRanges.Length == 0 || cloudflareRanges.Any(range =>
        !IPNetwork.TryParse(range, out var network) || network.BaseAddress.AddressFamily != AddressFamily.InterNetwork || network.PrefixLength == 0)))
{
    throw new InvalidOperationException("Set Parameters:cloudflare-ranges to Cloudflare's IPv4 CIDRs before deploying.");
}
if (publishing && !string.IsNullOrEmpty(deployerIp) &&
    (!IPAddress.TryParse(deployerIp, out var address) || address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != deployerIp))
{
    throw new InvalidOperationException("Parameters:deployer-ip must be one IPv4 address.");
}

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
        if (publishing)
        {
            for (var i = 0; i < cloudflareRanges.Length; i++)
            {
                app.Configuration.Ingress.IPSecurityRestrictions.Add(new ContainerAppIPSecurityRestrictionRule
                {
                    Name = $"cloudflare-{i + 1}",
                    IPAddressRange = cloudflareRanges[i],
                    Action = ContainerAppIPRuleAction.Allow,
                });
            }
            if (!string.IsNullOrEmpty(deployerIp))
            {
                app.Configuration.Ingress.IPSecurityRestrictions.Add(new ContainerAppIPSecurityRestrictionRule
                {
                    Name = "deployer",
                    IPAddressRange = $"{deployerIp}/32",
                    Action = ContainerAppIPRuleAction.Allow,
                });
            }
        }
    });

if (builder.ExecutionContext.IsRunMode)
{
    // A stable dev key so tokens survive AppHost restarts. Never used outside your machine.
    var devJwtKey = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes($"aspire-academy-dev-{Environment.MachineName}")));
    api.WithEnvironment("Jwt__Key", devJwtKey)
        .WithEnvironment("Auth__ApiOrigin", api.GetEndpoint("http"));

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
        .WithEnvironment("Cors__Origins", builder.AddParameter("cors-origins"))
        .WithEnvironment("Auth__ApiOrigin", builder.AddParameter("api-origin"))
        .WithEnvironment("Auth__SiteOrigin", builder.AddParameter("site-origin"))
        .WithEnvironment("Ingress__TrustCloudflare", publishing ? "true" : "false");
}

builder.Build().Run();
