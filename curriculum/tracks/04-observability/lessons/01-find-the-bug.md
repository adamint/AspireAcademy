---
title: Follow a failed request
order: 1
challenge: observability-find-the-bug
---

The Bazaar storefront says the catalog is unavailable. Both `web` and `api` can be healthy while this happens. Their health checks don't request the catalog through the storefront, so they don't catch this bug. Follow the request that actually failed.

Start `observability-find-the-bug` in a fresh workspace. This challenge replaces the storefront entry point to reproduce the bug. If you already have a Bazaar workspace, save your local changes before using `aspire-academy start observability-find-the-bug --reset`.

## Start with the request

Run `aspire run`, wait for the services to start, and open `web` from the dashboard. Then open **Traces** and pick the recent request to `/` on `web`. Expand the outgoing HTTP span, then look at the corresponding `api` span. Those spans share a trace ID because the HTTP client propagates the trace context and the API continues it. The AppHost's `web` to `api` reference sets up service discovery; the telemetry registrations in ServiceDefaults are what let you see the call.

The status on the outer request tells you what the browser got. The outgoing call's status tells you what `api` sent back. A response from `api` is useful evidence: the request reached the service, so there's no reason to change its port or connection string yet. Look at the path on the HTTP span and compare it with the routes the API actually maps. The same trace also shows how much time was spent in each service.

## Check what the web app saw

Open the structured logs for that trace from the trace details. Look for the `Catalog request` warning on `web`. The starter logs the failure with a message template:

```csharp
logger.LogWarning("Catalog request to {CatalogPath} returned {StatusCode}",
    catalogPath, (int)response.StatusCode);
```

`CatalogPath` and `StatusCode` are fields you can inspect separately from the message. Console logs are handy when a process won't start. Here, the structured log gives you the two values from the failed call without sorting through every request the web app has handled.

See [the dashboard walkthrough](https://aspire.dev/dashboard/explore/) for the trace and log filters.

## Try it

Fix the outgoing path in `Bazaar.Web/Program.cs`. Keep the API's existing route and the warning for real failures. Restart with `aspire run` and reload the storefront. Open the new trace and confirm the catalog call succeeded and the page shows the products. Returning `200` with an empty list isn't the same as fixing the request.

Stop the app and run `aspire-academy check`. It loads the storefront and checks for a seeded product.
