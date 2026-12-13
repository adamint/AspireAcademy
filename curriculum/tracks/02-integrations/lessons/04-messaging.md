---
title: Accepted is not processed
order: 4
challenge: integrations-messaging
---

Connect the supplied publisher and worker to RabbitMQ. Once an order gets `202 Accepted`, check what the worker did with it.

The API returns `202` after the broker confirms the publish. It publishes with `mandatory` and confirm tracking, so an unroutable message isn't silently accepted. A routed message can still sit in a queue the worker doesn't read. The worker acknowledges a delivery **after** writing the order's `processed` state to PostgreSQL. Seeing `processed` proves the write, not that RabbitMQ received the acknowledgment.

Run `aspire-academy check`. If the app is running, set `API_URL` to the API address. Submit an order, then set `ORDER_ID` from the response:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":2,"quantity":3}'
curl "$API_URL/development/orders/$ORDER_ID"
```

Which boundary has your order crossed when the second request still says `pending`?
