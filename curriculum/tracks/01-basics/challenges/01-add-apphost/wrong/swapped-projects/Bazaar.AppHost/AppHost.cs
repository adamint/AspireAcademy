var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("api", "../Bazaar.Web/Bazaar.Web.csproj");

builder.AddDotnetProject("web", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithExternalHttpEndpoints();

builder.Build().Run();
