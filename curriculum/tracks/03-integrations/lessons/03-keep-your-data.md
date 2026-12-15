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

`dotnet .academy/academy.cs check` inspects the mounts, writes a price into a scratch copy of the database, and restarts PostgreSQL. It checks the uncached `/products/5` afterward. The list is the wrong probe: Redis can return an old copy even if PostgreSQL lost the row. The check doesn't touch your workspace's volume.
