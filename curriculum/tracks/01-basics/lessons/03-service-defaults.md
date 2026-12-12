---
title: ServiceDefaults and health checks
order: 3
challenge: basics-service-defaults
---

Running under Aspire gets you a dashboard, but right now it's mostly empty. Your services don't send any telemetry, and Aspire can't tell a healthy API from one that's stuck at startup. ServiceDefaults fixes both in one shared project.

## Add the project

```bash
dotnet new aspire-servicedefaults -n Bazaar.ServiceDefaults
dotnet sln Bazaar.slnx add Bazaar.ServiceDefaults
dotnet add Bazaar.Api reference Bazaar.ServiceDefaults
dotnet add Bazaar.Web reference Bazaar.ServiceDefaults
```

It's a normal class library with one file, `Extensions.cs`, that you own and can edit. It sets up:

- OpenTelemetry logs, metrics and traces, exported to the dashboard
- service discovery for every `HttpClient`
- standard resilience (retries, timeouts, circuit breakers) for outgoing HTTP
- health check endpoints

## Use it in both services

Two lines per service:

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// ...your existing registrations

var app = builder.Build();

app.MapDefaultEndpoints();
```

`MapDefaultEndpoints()` maps `/health` (is it ready for traffic?) and `/alive` (is the process OK?). By default they're only mapped in Development, so you don't expose them publicly by accident. Aspire runs your projects with their Development launch profile, so locally they're there.

## Tell the AppHost about them

The services have health endpoints now, but the AppHost doesn't know to use them:

```csharp
var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");
```

Now the dashboard shows each resource as Healthy or Unhealthy based on a real request, not just "the process is running". That also matters for `WaitFor`, which you'll use in the next lesson.

## Try it

Run `aspire run`, open the dashboard and click through **Structured logs** and **Traces**. Request the web page a few times and watch the traces show up. Then:

```bash
aspire-academy check
```

This check starts your app and waits for both services to report healthy, so it takes a bit longer than the last one.
