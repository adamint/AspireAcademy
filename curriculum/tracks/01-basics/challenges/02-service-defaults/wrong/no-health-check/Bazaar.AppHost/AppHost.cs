var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints();

builder.Build().Run();
