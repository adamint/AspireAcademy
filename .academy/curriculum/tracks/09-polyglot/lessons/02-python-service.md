---
title: Find the missing Python span
order: 2
xp: 20
challenge: polyglot-python-service
---

`GET /api/recommendations` through `storefront` returns product IDs, but the trace ends at `api`. The next hop is `recommendations`, a FastAPI app hosted by Uvicorn. The C# AppHost already supplies the [optional-dependency wiring](/tracks/config/04-connection-string/); leave it in place.

`AddUvicornApp` supplies OTLP settings to the Python process. That sets the destination and service identity; it doesn't instrument FastAPI itself. The starter disables FastAPI's native tracing and sets up export in `recommendations/telemetry.py`. Inspect what's missing on the request path in `main.py`. See [Python instrumentation](https://aspire.dev/dashboard/standalone-for-python/).

<div class="predict">

**Predict:** You add a span inside the Python handler and see it in the dashboard. Does that prove it's part of the API's trace?

<details><summary>Check your answer</summary>

No. The receiver has to extract the W3C `traceparent` and use it as the parent context. Two spans with the same route name can still belong to separate traces. That distinction matters when many requests hit the same route at once.

</details>
</div>

Fix `recommendations/main.py`, then run `dotnet .academy/academy.cs check`. It checks for a Python server span first, then checks that the same trace contains both `api` and `recommendations`. Vite forwards the request here; it isn't a graded span producer.
