---
title: Cache the catalog with Redis
order: 2
challenge: integrations-redis
---

Open the Bazaar homepage twice and you get the same list of products. But the API queried PostgreSQL and serialized the list both times. For this endpoint, we can reuse the whole response for a short period. PostgreSQL still owns the catalog; Redis just holds a copy of the response.

## Cache the response, not the table

Output caching sits in front of the handler. On a miss, the request reaches the handler, which gets products from PostgreSQL. On a hit, the middleware can send the saved response without running the handler at all. A distributed data cache works at a different level: your handler still runs, but it might fetch objects from the cache instead of the database.

An in-memory output cache would work for one API process. Redis gives API instances a cache they can share. We're only opting the public product list into caching. Leave `/products/{id}` alone so you still have an uncached view of a particular row.

## Wire up both sides

Add the Redis hosting package to the AppHost and a resource named `cache`. The `api` project needs a reference to it and a wait, just like it did for the database. If the dashboard shows Redis running but the API can't connect, check the API's environment for `ConnectionStrings__cache`. Waiting for Redis doesn't give the API that setting.

In the API, the `Aspire.StackExchange.Redis.OutputCaching` package provides a Redis-backed output cache store. It reads the connection from the name you pass at registration. Register that before building the app, then call `UseOutputCache()` on the built app. The last piece is the opt-in on the route you want to cache. For example:

```csharp
app.MapGet("/shipping-options", () => new[] { "standard", "express" })
    .CacheOutput();
```

Don't add that route to Bazaar. Use the same policy on the product list. With the default policy a successful, cacheable response can be reused for 60 seconds. That means an updated price can be visible on the uncached route before it shows up on the list. Think about what can safely be stale before using this on another endpoint.

See [Redis output caching](https://aspire.dev/integrations/caching/redis-output/redis-output-connect/) for the registration and options.

## Try it

Run `aspire run` and open the store twice in quick succession. In the dashboard, look at the `/products` requests under **Traces**. On a cold request, the API queries PostgreSQL. On a cache hit, that query isn't there. If both requests were hits, wait a minute and try again without opening the store in between.

Stop the app and run `aspire-academy check` to verify the Redis wiring.
