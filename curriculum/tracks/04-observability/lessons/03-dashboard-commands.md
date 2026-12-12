---
title: Clear the catalog cache from the dashboard
order: 3
challenge: observability-dashboard-commands
---

Sometimes you want to see the uncached catalog without waiting for the output cache to expire. Add a command to the `api` resource that evicts the catalog response from Redis. Put a link to the catalog JSON next to it so you don't have to copy the API URL and type the path every time.

Run `aspire-academy start observability-dashboard-commands`. A fresh workspace for this challenge already has the catalog fix and order telemetry from the two earlier solutions.

## Evict one thing

The API's `/products` handler already opts into output caching. Tag that policy with `catalog`. A tag groups cached responses so you can invalidate them together. Here's the pattern on another route:

```csharp
app.MapGet("/shipping-options", GetShippingOptions)
    .CacheOutput(policy => policy.Tag("shipping"));
```

Map the admin endpoint in `Bazaar.Api/Program.cs`, inside an `app.Environment.IsDevelopment()` guard. Inject `IOutputCacheStore` and call `EvictByTagAsync` with the same tag you set on the product list. Use `POST` because the endpoint changes state. This removes only cached responses with that tag. It doesn't empty Redis or touch the products in PostgreSQL. Don't expose this endpoint in a deployed API without deciding who is allowed to call it.

## Wire up the dashboard

In `Bazaar.AppHost/AppHost.cs`, attach the command to `api` in run mode. `WithCommand` takes a stable name, display text, and a callback. Resolve the `http` endpoint URL inside the callback, after Aspire has assigned the port. Make the request with the callback's cancellation token. Return a failure result if the API returns anything other than success. I like to include the status code here, since it tells you whether to look for a missing route or an error inside the handler.

Use `WithUrlForEndpoint` to label the API's `http` URL and set a relative path to the catalog. This is a shortcut in the dashboard, not a new route or a fixed port. See [custom resource commands](https://aspire.dev/fundamentals/custom-resource-commands/) and [custom resource URLs](https://aspire.dev/fundamentals/custom-resource-urls/) for the options.

## Try it

Run `aspire run` and open **Catalog JSON** on `api` to prime the cache. In the API resource's actions menu, select **Clear catalog cache** and check the command result. Open **Catalog JSON** again. The products should still be there. In **Traces**, the first catalog request after the clear should query PostgreSQL again.

Run `aspire-academy check`. It checks which resource owns the command. Opening the link and running the command in the dashboard are how you check the URL and the eviction itself.
