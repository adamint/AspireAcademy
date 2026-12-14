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

To reproduce a slow stock lookup, copy the `supplier` URL from the dashboard into `SUPPLIER_URL`:

```bash
curl -i "$SUPPLIER_URL/faults" -H 'Content-Type: application/json' \
  -d '{"mode":"slow","delayMs":3000}'
curl -i "$API_URL/catalog/live"
curl "$SUPPLIER_URL/faults/stats"
```

Send `{"mode":"none"}` to `/faults` before trying another scenario. The [supplier README](Bazaar.Supplier/README.md) lists the controls.
