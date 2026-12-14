---
title: Accepted is not processed
order: 4
xp: 175
challenge: integrations-messaging
---

`POST /orders` gets a broker confirm before returning `202 Accepted`. The [RabbitMQ integration](https://aspire.dev/integrations/messaging/rabbitmq/rabbitmq-connect/) supplies the connection; it doesn't choose a queue for the consumer. The publisher uses `mandatory` with confirm tracking so an unroutable message fails instead of looking accepted. A message routed to an unread queue still gets confirmed.

If `202` comes back and the row stays pending, compare the publisher's routing key with the queue the worker subscribes to. If they match, use the order ID to follow the delivery into PostgreSQL. A publisher confirm and a consumer acknowledgment are separate signals.

<div class="predict">

**Predict:** The worker commits its update and then dies before RabbitMQ receives the acknowledgment. Is moving the acknowledgment before the update a fix?

<details><summary>Check your answer</summary>

No. Acking first creates a window where the broker drops the message and the worker hasn't written anything. With **at-least-once delivery**, leaving it unacknowledged allows another attempt, which may repeat work that already committed.

</details>
</div>

Make the consumer **idempotent** using the order ID. Record the first fulfillment and mark the order processed in one atomic database write. A separate read-then-write check lets two consumers both see `pending`. Duplicate deliveries still need an acknowledgment but don't get a second fulfillment.

Run `aspire-academy check`. It submits an order, waits for the worker's write, then publishes the same ID and payload again through RabbitMQ. Two deliveries and one durable fulfillment show that the duplicate reached the consumer and didn't repeat its effect. The replay models a duplicate, not a process crash. It doesn't test the separate gap between the HTTP handler inserting the row and publishing the message.
