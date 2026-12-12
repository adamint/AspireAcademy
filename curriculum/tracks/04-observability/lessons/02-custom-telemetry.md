---
title: Count the orders the API accepts
order: 2
challenge: observability-custom-telemetry
---

The HTTP trace for `POST /orders` tells you how long the request took. It doesn't name the part where Bazaar publishes to RabbitMQ. And if you want to know how many orders the API accepted in the last minute, it's much easier to look at a counter than to count requests by hand.

Run `aspire-academy start observability-custom-telemetry` to get the supplied helper and tests. You can run it in the workspace where you fixed the catalog; it adds the new files without overwriting that fix.

## Record at the boundary

Put an `ActivitySource` and a `Meter` in `Bazaar.Api/OrderTelemetry.cs`. Give both the name `Bazaar.Orders`. Keep them and the counter for the lifetime of the process. Creating them on each request makes it harder for the telemetry provider to track their instruments.

Here's the pattern for timing part of a request:

```csharp
using var activity = source.StartActivity("shipping.quote");
await RequestQuoteAsync(cancellationToken);
```

For Bazaar, use `orders.publish` and wrap the work that sends the message. Disposing the activity ends the span. `StartActivity` can return `null` when nobody is listening; that's fine, and the order should still go through.

Use a `Counter<long>` named `orders_placed` and add one only after `BasicPublishAsync` completes. A request for three skillets is still one accepted order. The metric doesn't say the worker processed the message; it says the API published it successfully. Don't tag the metric with order IDs. Each distinct ID would create a new time series, and the ID belongs in an individual log or trace if you need it there.

## Subscribe to what you emit

In `Bazaar.ServiceDefaults/Extensions.cs`, use `AddSource` in tracing and `AddMeter` in metrics. These take the source and meter names, not the span or counter name. Keep the existing HTTP instrumentation. It gives `orders.publish` a parent span so you can see where the publish fits into the request.

[C# Service Defaults](https://aspire.dev/fundamentals/service-defaults/) shows where those providers are configured.

## Try it

Run `aspire run`, copy the API URL from the dashboard, and send an order:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":3}'
```

Look for `202`, then open the API trace and find `orders.publish`. In **Metrics**, select `api` and find `orders_placed` under `Bazaar.Orders`. Give the exporter a few seconds to send the next batch. Try an invalid quantity too. You should get `400`, with no publish span for that request.

Run `aspire-academy check`. The supplied tests use ServiceDefaults and collect telemetry in the test process. They don't need RabbitMQ or a running dashboard.
