---
title: Clear the catalog cache from the dashboard
order: 3
challenge: observability-dashboard-commands
---

Add a command to `api` that makes the catalog list refresh without changing PostgreSQL or clearing all of Redis. `/products` already caches responses under the `catalog` tag. Evict that tag in the Development-only API handler. The environment guard keeps the route out of Production; it doesn't authorize callers in Development. Use it only in this local sample.

[`WithHttpCommand`](https://aspire.dev/fundamentals/http-commands/) is enough here. Register it in run mode and name the `http` endpoint. Aspire uses its allocated address, sends POST by default, and treats a non-2xx response as a failed command. The command result tells you what HTTP returned, not whether the data changed.

Set `API_URL` to the `api` URL. Run these together so the cached response doesn't expire between requests:

```bash
curl -s "$API_URL/products"
curl -fsS -X PUT "$API_URL/development/catalog/5/price" \
  -H 'Content-Type: application/json' -d '{"price":51.25}'
curl -s "$API_URL/products/5"
curl -s "$API_URL/products"
```

Use a different price if you've already set `51.25`. The item route should show the new price while the list still shows the old one. Run **Clear catalog cache** from `api`'s resource actions, then fetch `/products` again. Does the list now agree with the item?
