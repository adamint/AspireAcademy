---
title: Restore the catalog cache command
order: 2
xp: 20
challenge: observability-dashboard-commands
---

Support changed a price, but customers still see the old list. The local AppHost already ships a **Clear catalog cache** action for `api`. It isn't working. Figure out which operation failed before restarting anything.

This is **partial failure**: the same API can handle product lookups while a maintenance action fails. A green resource row doesn't prove every operation on that resource works. Check the user-facing symptom, then use telemetry to narrow the failure down to the command rather than the whole API or PostgreSQL.

Set `API_URL` to the `api` URL from **Resources**. Run these together so the cached response doesn't expire between requests:

```bash
curl -s "$API_URL/products"
curl -fsS -X PUT "$API_URL/development/catalog/5/price" \
  -H 'Content-Type: application/json' -d '{"price":51.25}'
curl -s "$API_URL/products/5"
curl -s "$API_URL/products"
```

Use a different price if you've already set `51.25`. The item route should show the new price while the list still shows the old one. The [Integrations track](/tracks/integrations/) covers why.

In **Resources**, open `api`'s actions and select **Clear catalog cache**. In **Structured Logs**, filter to `api` and look for the warning from that attempt. You can also run the action with `aspire resource api clear-catalog-cache`. The action calls the local API; a non-2xx response fails the action. The maintenance route is Development-only in this sample, not an authorized production admin endpoint.

<div class="predict">

**Predict:** The command reports success, but `/products` still has the old price and `/products/5` has the new one. What does the success prove?

<details><summary>Check your answer</summary>

The maintenance endpoint accepted the operation. It doesn't prove the action invalidated the cached list. Check which tag the operation evicted and compare the list with the item again.

</details>
</div>

After fixing the configuration, try the same sequence with a different price. Verify that the list is stale before the action and current right after. Don't wait for the cache to expire; that wouldn't test the action. You'll author a command in [Extend Aspire](/tracks/extending/). Here you're using the one already supplied.
