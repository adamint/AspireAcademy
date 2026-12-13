---
title: Reference the shipping partner
order: 2
challenge: config-external-service
---

Add a quote endpoint without making the catalog wait on the shipping partner. `AddExternalService` models an address for a service someone else runs. `WithReference` supplies that address to `api`; don't put the partner on the API's startup path.

The supplied `Parameters:shipping-url` ends in `/v1/`. Set the named client's base address to `https+http://shipping/` and ask for `quote.json`. [Service discovery](https://aspire.dev/fundamentals/service-discovery/) prepends the discovered path. Request `/v1/quote.json` yourself and the partner sees `/v1/v1/quote.json`.

Use a two-second `HttpClient.Timeout` on `shipping`. That's the budget for the whole HTTP call, not a fresh two seconds per retry. Reject an empty object: a missing amount isn't a zero-price quote. Return a generic 502 for invalid JSON, missing fields, an upstream HTTP error or a timeout, without swallowing caller cancellation.

In the same workspace run `aspire-academy start config-external-service`, then `aspire-academy check` when ready. The supplied Development fixture stands in for the network after service discovery has resolved the URI. It checks the resolved path and gives you a valid, empty and slow response without another terminal or a live account.
