---
title: Which response is stale?
order: 2
challenge: integrations-redis
---

Make `GET /products` reuse a response from Redis while `GET /products/5` still shows the current price.

An output cache hit can skip the handler entirely. After you register the [Redis-backed store](https://aspire.dev/integrations/caching/redis-output/redis-output-connect/) and add the middleware, the list still needs its own cache policy. Leave detail alone so you have one route that reads the row.

Run `aspire-academy check`. It reads both routes, edits product 5, and reads both again. Detail should see the edit; the list should not. Then the check evicts the `catalog` tag from Redis and reads the list again. If the list stays stale, check the tag and whether Redis is actually storing the response. A per-process cache can pass the first comparison and still fail the eviction.
