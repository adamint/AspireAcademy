# Bazaar

Run the AppHost from this folder with Docker running:

```bash
aspire run
```

Open `web` from the Aspire dashboard. The API reads its catalog from PostgreSQL and caches `GET /products` in Redis. The PostgreSQL volume keeps catalog edits when the container is replaced.

To try the worker, copy the `api` URL from the dashboard into `API_URL`:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":1}'
```

The API queues the order in RabbitMQ and returns `202 Accepted`. Copy the response's `orderId` into `ORDER_ID`, then check the worker's update:

```bash
curl "$API_URL/development/orders/$ORDER_ID"
```

The Development-only route shows `processed` once the worker has updated the order.
