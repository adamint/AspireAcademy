---
title: Trace an order across RabbitMQ
order: 1
xp: 20
challenge: observability-custom-telemetry
---

The API accepts an order, but the worker updates its status later. A trace should tell you where the time went without making you search two sets of logs for an order ID. If you haven't used the dashboard yet, start with [Find the broken catalog request](/tracks/operate/01-find-the-bug/).

## What Aspire wires

The local dashboard receives OpenTelemetry over OTLP. Aspire gives each project resource the receiver address (`OTEL_EXPORTER_OTLP_ENDPOINT`), protocol and any required headers, and a service identity (`OTEL_SERVICE_NAME`). **Don't copy the headers from one resource to another.** They can contain credentials. Those settings tell the exporter where and how to send signals; they don't instrument your code.

Bazaar's `AddServiceDefaults` registers ASP.NET Core and HttpClient tracing, request and runtime metrics, and an OpenTelemetry logging provider. It enables the OTLP exporter when the endpoint is set. Your `ActivitySource` and `Meter` emit signals; the SDK listens to the names you subscribe to and exports what it collects. You can have a working exporter that never sees your custom span because the source wasn't registered. `StartActivity` can return `null`, so the work in its scope must still run.

## What has to cross the queue

For HTTP, the client and server instrumentation carry W3C trace context with the request. RabbitMQ has message headers, not HTTP headers. The publisher has to send its context in the message (`traceparent`, and `tracestate` if present); the consumer has to extract it and start its span under that context. This is **trace propagation**: the trace ID identifies the whole operation, and each hop gets its own span ID. The order ID helps a person search the logs, but it doesn't establish a trace relationship.

Aspire 17.0.1's RabbitMQ client integration subscribes to RabbitMQ.Client's own activity sources by default. This lab turns that tracing off on both ends so you can see exactly what your code propagates. The RabbitMQ client still sends and receives messages normally. Keep the worker's existing structured `Processed order {OrderId}` log inside the consumer span; OpenTelemetry attaches the active trace and span IDs, separately from the searchable `OrderId` field.

<div class="predict">

**Predict:** Both services successfully export spans, but the API and worker have different trace IDs for the same order. Is the OTLP receiver the first thing you'd debug?

<details><summary>Check your answer</summary>

No. The receiver got both spans. Look at what the publisher put in the message headers and whether the worker used the extracted context as its parent.

</details>
</div>

## Count at the boundary you care about

An order accepted by RabbitMQ isn't an order processed by the worker. Put the publish span around the broker call, not the product lookup. A confirmed publish represents one accepted order even when it contains three items. Keep the instruments for the life of the process; don't create one meter per request.

<div class="predict">

**Predict:** Would you add the order ID as a counter dimension to find which accepted order is still pending?

<details><summary>Check your answer</summary>

No. The counter measures a total, not a backlog. An ID creates a new set of metric labels for every order; put the ID on a log or span and use the queue or order status to diagnose pending work.

</details>
</div>

## Check what went out

After your changes, run `aspire run`. Set `API_URL` to the `api` URL from **Resources** and send an accepted order and a rejected one:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":3}'
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":0}'
```

Open the accepted request in **Traces**. Expand the API publish and worker processing spans. Do both show the queue and quantity? In **Structured Logs**, filter to `worker` and open the processed-order log: its trace ID should match. Compare with the rejected request, which shouldn't have a publish span. In **Metrics**, find `orders_placed` under `Bazaar.Orders` for `api`; allow for the next export if it's not there yet. The accepted request increased it by one, not three.
