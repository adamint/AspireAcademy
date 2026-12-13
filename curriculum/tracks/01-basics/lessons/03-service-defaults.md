---
title: ServiceDefaults and health checks
order: 3
challenge: basics-service-defaults
---

Give `api` and `web` a readiness probe. A process can be Running before it's ready to serve requests.

```bash
dotnet new aspire-servicedefaults -n Bazaar.ServiceDefaults
dotnet sln Bazaar.slnx add Bazaar.ServiceDefaults
dotnet add Bazaar.Api reference Bazaar.ServiceDefaults
dotnet add Bazaar.Web reference Bazaar.ServiceDefaults
```

In each `Program.cs`, call `builder.AddServiceDefaults()` before `builder.Build()` and `app.MapDefaultEndpoints()` after it. The shared project belongs to your app. The template configures OpenTelemetry and adds resilience and service discovery to factory-created `HttpClient` instances (not `new HttpClient()`). Export still needs an OTLP destination.

`MapDefaultEndpoints()` maps two routes in Development. Both Bazaar launch profiles are named `http` and set `ASPNETCORE_ENVIRONMENT=Development`.

- `/health` runs all registered checks and returns 503 if the result is unhealthy.
- `/alive` runs only checks tagged `live`. The template's `self` check says nothing about the catalog or a database.

In `Bazaar.AppHost/AppHost.cs`, chain `.WithHttpHealthCheck("/health")` onto both resources. This tells the AppHost what to probe; it doesn't create a route in either service.

## Try it

Run `aspire-academy check`. On the API, `?simulate-not-ready=1` makes the starter's untagged check fail. Predict the status from `/health` and `/alive` with that query before you look at the results.
