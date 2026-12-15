# Bazaar incident workspace

Run `aspire start --isolated` with Docker up. Open `web`, `api` and `supplier` from the dashboard. Use the dashboard URLs; the ports can change between runs.

The storefront reads the catalog through `api`. The catalog uses Postgres and Redis; dispatch goes through RabbitMQ and `worker`. `migrations` prepares the database once per AppHost run. `supplier` is a local fault fixture, not a production dependency.

The development probes on `web` (`/diagnostics/catalog/alive` and `/diagnostics/catalog/health`) relay the corresponding API status codes. Use them if the API is still reachable but Aspire reports it unhealthy.

See `Bazaar.Supplier/README.md` for the fault controls. Reset the supplier to `none` after an experiment. The development order inspection and replay routes are supplied by the Academy; don't edit them.

The starter writes the order and publishes its message in separate steps. In the incident lab, test what happens to that order when the broker is offline and after it comes back.
