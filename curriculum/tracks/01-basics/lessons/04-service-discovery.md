---
title: Service discovery
order: 4
challenge: basics-service-discovery
---

Time to delete the hardcoded URL. Instead of the web app knowing where the API lives, the AppHost tells it.

## Reference the API

```csharp
var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);
```

`WithReference(api)` injects the API's endpoints into the web app as configuration. Open the web resource's environment variables in the dashboard and you'll see entries like:

```
services__api__http__0 = http://localhost:54321
```

`WaitFor(api)` holds the web app back until the API is healthy. Without it, the web app can start first and fail its first requests, which is the kind of flaky startup bug that eats an afternoon.

## Use a logical name

ServiceDefaults already turned on service discovery for every `HttpClient`, so the web app can ask for the API by name:

```csharp
builder.Services.AddHttpClient("api", client =>
    client.BaseAddress = new Uri("https+http://api"));
```

`https+http://api` means "the `api` service, preferring HTTPS when it has an HTTPS endpoint". Service discovery resolves it from the configuration that `WithReference` injected. Delete `ApiBaseUrl` from `appsettings.json` while you're there, since nothing reads it anymore.

The same code works when you deploy. The AppHost passes the deployed API's address the same way, so there's no per-environment URL to manage.

## Try it

Run `aspire run` and load the web page. Then open **Traces** in the dashboard and pick a request to `/`. You'll see one trace that crosses both services: the web request, the outgoing HTTP call and the API handling `/products`.

```bash
aspire-academy check
```

The grader starts the app on random ports and loads the store page, so this one only passes if discovery really works.
