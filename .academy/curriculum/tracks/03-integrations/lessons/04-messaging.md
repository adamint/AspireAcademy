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

Run `dotnet .academy/academy.cs check`. It publishes the same order twice and checks for two committed delivery records but one fulfillment. Then it forces the first write for a new order to fail inside PostgreSQL. That order should have one committed delivery record and one fulfillment after RabbitMQ redelivers it. The failed attempt doesn't increment either counter because neither write committed. If you acknowledge first, the broker has nothing left to retry.

Negatively acknowledge the failed write so RabbitMQ can requeue the message. The lab retries one serialization failure. A production consumer needs a dead-letter policy for exhausted retries; an outbox addresses the separate gap between inserting an order and publishing it.
