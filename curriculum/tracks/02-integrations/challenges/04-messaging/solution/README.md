# Bazaar

Run the AppHost from this folder with Docker running:

```bash
aspire run
```

Open `web` from the Aspire dashboard. The API reads its catalog from PostgreSQL and caches `GET /products` in Redis. The PostgreSQL volume keeps catalog edits between runs. Open **Manage (pgweb)** on `postgres` in the dashboard to inspect the database.

To try the worker, copy the `api` URL from the dashboard into `API_URL`:

```bash
curl -i "$API_URL/orders" -H 'Content-Type: application/json' \
  -d '{"productId":5,"quantity":1}'
```

The API queues the order in RabbitMQ and returns `202 Accepted`. Look for the same order ID in the worker's logs.
