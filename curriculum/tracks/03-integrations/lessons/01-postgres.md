---
title: Give the catalog a PostgreSQL database
order: 1
xp: 175
challenge: integrations-postgres
---

From `Bazaar.AppHost`, run `aspire add postgres --version 17.0.1`. This installs the [hosting integration](https://aspire.dev/integrations/databases/postgres/postgres-host/); it doesn't add a resource or tell the API how to connect. The starter already has the [client integration](https://aspire.dev/integrations/databases/postgres/postgres-connect/).

Treat PostgreSQL as a **backing service**: the API asks for `catalogdb` by name, not a local port, password or container name. The AppHost reference injects `ConnectionStrings__catalogdb`. The client turns that connection string into a pooled data source. `postgres` is the server resource; its connection string doesn't select the logical database you want.

<div class="predict">

**Predict:** `catalogdb` is healthy and `catalog-seed` is running. Can the API assume the products table is ready yet?

<details><summary>Check your answer</summary>

No. The database can accept connections while the job is still creating its schema and inserting rows. The API needs the job's successful exit, not the database's readiness or the job's running state.

</details>
</div>

That's **startup vs. runtime**: [`WaitForCompletion`](https://aspire.dev/fundamentals/database-patterns/) gates local startup on a successful exit. It doesn't re-run the job on a later outage or add a deployment migration step. This sample keeps a startup initializer for modes that don't run the local seed. A production schema change needs its own rollout and rollback plan.

Run `dotnet .academy/academy.cs check` from the workspace root. It checks the dependency graph, edits product 5 in PostgreSQL, then reads the list and detail. The rows have to exist before the edit; returning a copy of the seed won't reflect the changed price.
