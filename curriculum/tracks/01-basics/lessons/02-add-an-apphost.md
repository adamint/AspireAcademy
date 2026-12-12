---
title: Add an AppHost
order: 2
challenge: basics-add-apphost
---

The AppHost is a small program whose only job is to describe your app. It's code, not YAML, so you get IntelliSense, refactoring and the same language as the rest of your app.

## Create it

From the folder with `Bazaar.slnx`, run:

```bash
aspire init
```

`aspire init` sees the solution and creates a project-based AppHost in `Bazaar.AppHost/`. It doesn't change your services. You get an `AppHost.cs` that starts empty:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.Build().Run();
```

## Add your services

Each thing Aspire runs is a **resource**. Your existing .NET projects become resources with `AddDotnetProject`, pointing at the project file relative to the AppHost folder:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints();

builder.Build().Run();
```

The name matters. `api` is how the dashboard labels the resource, and later it's how other resources find it.

`WithExternalHttpEndpoints()` marks the web app's endpoints as public. Locally it doesn't change much, but when you deploy, it's the difference between a site people can reach and one that's internal-only. The API stays internal.

Add the AppHost to the solution too, so your IDE and `dotnet build` pick it up:

```bash
dotnet sln Bazaar.slnx add Bazaar.AppHost
```

## Run it

```bash
aspire run
```

The CLI builds everything, starts both services and prints a dashboard link. Open it and you'll see `api` and `web` in the resources list, with their URLs, console logs and environment variables one click away.

One thing you'll notice: the web page might fail to load products. Aspire assigns ports itself, so the hardcoded `ApiBaseUrl` can point at the wrong place. That's the next few lessons.

## Try it

```bash
aspire-academy check
```

The grader builds your AppHost and inspects the app model it produces. It checks for real resources and endpoints, not for particular strings in your code, so any AppHost that describes the same app passes. If a check fails, `aspire-academy hint` gives you a nudge.
