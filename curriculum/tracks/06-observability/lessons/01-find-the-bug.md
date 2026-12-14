---
title: Follow a failed request
order: 1
challenge: observability-find-the-bug
---

Open the `web` endpoint after `aspire run`. The storefront returns 502, but both `web` and `api` are healthy. The health checks don't exercise this request.

In [**Traces**](https://aspire.dev/dashboard/explore/), pick the recent `GET /` on `web` and expand its child spans. The HTTP client propagates trace context, so the outgoing call and the receiver's server span are part of the same trace. The outer 502 tells you what the browser got, not what caused it.

Find the first failing child span. Did the request reach another service? What did that service actually return? Open the structured logs for the trace and use the warning's request path and status fields to check your diagnosis.

Note the statuses, fix the caller, and restart the app. Reload the storefront and find the same spans in the new trace. Leave the API's contract and the storefront's error response intact. The check changes a product price and then simulates an API outage, so a fixed HTML page won't pass.
