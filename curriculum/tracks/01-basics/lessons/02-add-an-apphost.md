---
title: Add an AppHost
order: 2
challenge: basics-add-apphost
---

From the folder with `Bazaar.slnx`, run `aspire init --language csharp`. Use a C# AppHost for this exercise; that choice doesn't constrain the languages of the services it runs. If the generated `Bazaar.AppHost` project is missing from `dotnet sln Bazaar.slnx list`, add it with `dotnet sln Bazaar.slnx add Bazaar.AppHost`.

In `Bazaar.AppHost/AppHost.cs`, register both projects. Paths are relative to the AppHost directory:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj");
builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints();

builder.Build().Run();
```

`WithExternalHttpEndpoints()` marks existing HTTP(S) endpoints as external in the model. It doesn't add an endpoint or enforce access control. Mark only `web`, the entry point users open.

## Try it

Run `aspire-academy check` from the workspace. Then run `aspire run` and find `api` and `web` in the dashboard. Compare the API's listed URL with `ApiBaseUrl`. If the storefront can't load its products yet, leave that for [Service discovery](/tracks/basics/04-service-discovery/). Stop the AppHost when you're done.
