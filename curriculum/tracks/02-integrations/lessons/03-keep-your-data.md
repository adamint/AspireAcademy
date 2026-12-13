---
title: Keep your catalog between runs
order: 3
challenge: integrations-keep-data
---

Keep a price edit when the PostgreSQL container is replaced. Mount the volume on `postgres`, not `catalogdb`. Aspire 17.0.1 defaults to PostgreSQL 18, whose data volume mounts at `/var/lib/postgresql`, not the `/var/lib/postgresql/data` path used for PostgreSQL 17.

A [named volume](https://aspire.dev/fundamentals/persist-data-volumes/) can outlive its container. `ContainerLifetime.Persistent` keeps the container itself across AppHost restarts; it doesn't help if that container is replaced. Leave Redis disposable. It holds [copies of responses](/tracks/integrations/02-redis/), not the prices themselves.

Run `aspire-academy check` to inspect the mounts. To try a replacement in a disposable workspace, use the default session lifetime. Change product 5's price with `PUT /development/catalog/5/price` and JSON `{"price":43.25}`. Stop and start the AppHost without removing the volume. Check that the PostgreSQL container ID changed and `/products/5` still shows `43.25`. `WithPgWeb()` is optional if you'd rather inspect the row directly.
