---
title: Keep your catalog between runs
order: 3
xp: 100
challenge: integrations-keep-data
---

<div class="predict">

**Predict:** Your price edit survives restarting the AppHost with `ContainerLifetime.Persistent` but no volume. Does it survive replacing the PostgreSQL container?

<details><summary>Check your answer</summary>

No. Reusing the container reuses its writable layer; replacing it loses that layer. A writable [named volume](https://aspire.dev/fundamentals/persist-data-volumes/) is attached to the replacement separately.

</details>
</div>

Mount the server's data directory, not the logical database. Aspire 17.0.1 defaults to PostgreSQL 18; the integration mounts at `/var/lib/postgresql` for that image, not PostgreSQL 17's `/var/lib/postgresql/data`. A volume mounted in the wrong directory gives you a durable copy of the wrong files.

**Disposability** means a process can be replaced without losing state it owns. The API owns no catalog rows, and Redis only holds a copy of the list. Losing those responses costs a cache miss. Losing PostgreSQL's rows costs data. A volume protects against container replacement, not deletion of the volume or loss of the host.

`aspire-academy check` inspects the mounts and doesn't replace a container. To see the difference, run the AppHost with the default session lifetime and send `PUT /development/catalog/5/price` with `{"price":43.25}`. Stop and start the AppHost without removing the volume. In the dashboard, confirm that PostgreSQL has a new container ID; then request `/products/5`. If you only check the list, Redis can hide what happened to the row.
