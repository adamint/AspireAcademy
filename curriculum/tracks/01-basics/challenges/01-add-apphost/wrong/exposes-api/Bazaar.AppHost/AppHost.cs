var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithExternalHttpEndpoints();

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints();

builder.Build().Run();
