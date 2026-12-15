---
title: Which response is stale?
order: 2
xp: 150
challenge: integrations-redis
---

On a cache hit, output caching can return the stored HTTP response without calling `ProductStore`. With the [Redis-backed output cache](https://aspire.dev/integrations/caching/redis-output/redis-output-connect/), two API replicas can reuse the same response. That also means both replicas can serve the same stale price.

<div class="predict">

**Predict:** You warm `/products` and `/products/5`, then change product 5's price in PostgreSQL. The list alone is cached. Which route sees the edit first?

<details><summary>Check your answer</summary>

Detail sees it on its next read. The list keeps returning the old response until its entry expires or is evicted. That's **cache staleness**: committing the write doesn't invalidate a copy elsewhere.

</details>
</div>

Tag the list response so it can be evicted without clearing unrelated entries. A write path that invalidates should do it after the database commit; otherwise a concurrent read can refill the cache with the old row. Expiry still bounds how long a missed invalidation can leave that entry stale.

Run `dotnet .academy/academy.cs check`. It warms the list, edits the database and compares the two routes. Then it evicts the tag **directly in Redis** and reads the list again. If the list is still stale, check the tag and the store. A per-process cache can pass the first comparison but won't see the Redis eviction.
