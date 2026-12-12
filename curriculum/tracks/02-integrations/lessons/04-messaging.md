---
title: Send orders to a worker
order: 4
challenge: integrations-messaging
---

`POST /orders` should be able to accept an order without waiting for a worker to process it. Give the API and the worker a RabbitMQ broker in common. The API publishes an `order-placed` message, and the worker consumes it whenever it's running.

The starter includes both sides of the queue code. Start the challenge in a fresh workspace or use `aspire-academy start integrations-messaging --reset` after saving any local changes you want to keep. Switching without `--reset` won't add `Bazaar.Worker` or the provided API files.

## Give both projects the same broker

The broker belongs in the AppHost alongside PostgreSQL and Redis. A worker is a project resource, even though it doesn't listen for HTTP. The pattern for adding a project and wiring it to a broker looks like this:

```csharp
var broker = builder.AddRabbitMQ("notifications");

builder.AddDotnetProject("mailer", "../Mailer/Mailer.csproj")
    .WithReference(broker)
    .WaitFor(broker);
```

For Bazaar, use the `messaging` resource name and wire it to both `api` and `worker`. The worker doesn't need a reference to the API. The queue is how they communicate. Both projects need a reference for configuration and a wait so they don't try to connect while RabbitMQ is starting. Check for `ConnectionStrings__messaging` on both projects in the dashboard if one connects and the other doesn't.

## Check what was accepted

The starter has the `Aspire.RabbitMQ.Client` package in both projects. The worker already registers the client. On the API side, register it with the broker's resource name and map the supplied order endpoint. That registration injects an `IConnection`; the endpoint and the worker open channels on their own connections.

Both sides declare the same durable queue. That way, the API can publish before the worker has subscribed. `202 Accepted` means the broker confirmed the publish, not that an order has been processed. In this example processing is just a log line. The worker acknowledges the delivery after logging it. A real worker would also need to handle redelivery and avoid doing the same work twice.

See [RabbitMQ hosting](https://aspire.dev/integrations/messaging/rabbitmq/rabbitmq-host/) and [the RabbitMQ client integration](https://aspire.dev/integrations/messaging/rabbitmq/rabbitmq-connect/) for the AppHost and service APIs.

## Try it

Run `aspire run`. Copy the `api` URL from the dashboard into `API_URL`, then send an order for the skillet:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":1}'
```

Look for `202 Accepted` and an `orderId` in the response. Open the `worker` logs and find the same ID. Stop the app and run `aspire-academy check` to check how both projects are wired to the broker.
