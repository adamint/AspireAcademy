---
title: Give Bazaar predictable endpoints
order: 1
challenge: config-endpoints
---

The store can find `api` by name, but the terminal scripts we use to poke the catalog still need a URL. Give them a predictable local port. While we're here, give the API a second, named endpoint and let customers reach the web app over HTTPS.

Start `config-endpoints` in a fresh workspace. It starts where the integrations track left off, with PostgreSQL, Redis, RabbitMQ and the worker already wired up.

## Change the port callers use

`Bazaar.Api/Properties/launchSettings.json` gives the API an HTTP endpoint. Aspire reads that profile when it adds the project. To change the port Aspire exposes, edit the existing endpoint in the AppHost:

```csharp
catalog.WithEndpoint("http", endpoint => endpoint.Port = 5400);
```

Here `catalog` is an example project resource. `Port` is what callers use; `TargetPort` is what the service itself listens on behind the proxy. For Bazaar, set the API's HTTP endpoint to `5310` and leave the target alone. The store still uses service discovery, so there's nothing to change in `Bazaar.Web/Program.cs`.

If the AppHost reports that the port is in use, check for another copy of Bazaar or a script that left a listener running. A dynamic port doesn't have that problem, which is why I'd only pin one where someone actually needs it.

## Give the second endpoint a name

`WithHttpEndpoint(name: "management")` adds another endpoint, rather than modifying `http`. Give Bazaar's second endpoint the name `diagnostics`. It goes to the same API process, so `/health` is available there without adding a route. The name doesn't make this an admin-only listener. A separate access policy would take more than a second port.

## Expose the store, not the API

Add an `https://localhost:...` URL alongside the HTTP URL in the web project's active launch profile. Separate them with a semicolon. `WithExternalHttpEndpoints()` is already on `web`: it marks both HTTP and HTTPS endpoints as external, but it doesn't create either one. Keep that call on `web` only. In a deployment that honors external endpoints, that's the store's ingress, not the catalog API's.

See [how Aspire handles endpoints and proxies](https://aspire.dev/fundamentals/networking-overview/).

## Try it

Run `dotnet dev-certs https --trust` if your local development certificate isn't trusted, then run `aspire run`. Once the API is healthy, try `curl http://localhost:5310/products`. Use the dashboard's `diagnostics` URL to request `/health` and open the store from the HTTPS URL on `web`. The store should still show the catalog.

Stop the app and run `aspire-academy check`.
