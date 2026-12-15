var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("catalog", "../Bazaar.Api/Bazaar.Api.csproj");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints();

builder.Build().Run();
