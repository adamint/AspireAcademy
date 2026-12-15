---
title: Follow a failed request
order: 1
xp: 20
challenge: find-the-bug
---

Run `aspire start` in `operate/`. Open `web` from [Resources](https://aspire.dev/dashboard/explore/) or use the URL from `aspire describe web`. Request `GET /`: the storefront returns 502 while both services show healthy. Don't restart either service yet. You'd be taking a new sample without explaining the one you have.

<div class="predict">

**Predict:** The storefront returned 502. If the matching trace has an `api` server span that returned 404, what can you rule out?

<details><summary>Check your answer</summary>

The request reached a server and got an HTTP response. This isn't a failure to resolve or connect to that server. Check which path and service answered before blaming the network or changing a health probe.

</details>
</div>

In **Traces**, open the new `GET /` on `web`. Compare its server span, the outgoing client span, and the receiving server span. Read the HTTP status on the receiving span; don't rely on its error color. The trace ID ties the spans to one request, and the parent and child spans show which call produced the failure. A service name and nearby timestamp aren't enough to establish that link.

Open the structured logs for that trace and check the warning's path and status fields. From a terminal, `aspire otel traces web --limit 5` locates recent requests. Run `aspire otel spans --trace-id <id> --format Json` without a resource filter to see both sides of the call, then `aspire otel logs web --trace-id <id> --severity Warning` to find the warning. If the request isn't there yet, wait a few seconds for export and retry. `aspire logs web` reads the console stream instead: use it for failures before telemetry is available.

Partial failure is normal: `web` can answer while the catalog operation fails. Bazaar can't show current prices without the catalog, so a failed catalog request must stay a visible failure. Returning `200` with old prices or an empty list would tell the caller something the storefront doesn't know.

Fix the caller. Stop the AppHost with `aspire stop`, start it again to load the edit, and make the same request. Compare the new trace with the old one: the same two services should now agree on the catalog route. Stop the manual run and run `dotnet .academy/academy.cs check`; it changes a price and then forces a catalog 503.
