---
title: Count the orders the API accepts
order: 2
challenge: observability-custom-telemetry
---

Put a span around the RabbitMQ publish in `POST /orders`. Its duration should cover the awaited publish, not the product lookup or queue setup. Dispose the activity to end the span. `StartActivity` can return `null`; the order should still go through.

Count one order only after the confirmed publish succeeds. Three skillets are one order. The counter doesn't tell you whether the worker has processed it. Keep IDs off the counter: an unbounded set of attribute values can hit SDK limits even if the dashboard doesn't show a series for every ID.

Keep the `ActivitySource`, `Meter`, and `Counter<long>` in the supplied `OrderTelemetry.cs` for the lifetime of the process. Subscribe to the source and meter in [ServiceDefaults](https://aspire.dev/fundamentals/service-defaults/). Emitting telemetry, collecting it in the SDK, and exporting it to the dashboard are separate steps. The existing HTTP instrumentation supplies the parent request span.

Set `API_URL` to the `api` URL and send two requests:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":3}'
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":0}'
```

Compare the 202 and 400 traces. Which one has `orders.publish`? In **Metrics**, select `api` and look up `orders_placed` under `Bazaar.Orders`. Wait for the next export if it hasn't appeared yet. Did the total increase by one or by three?
