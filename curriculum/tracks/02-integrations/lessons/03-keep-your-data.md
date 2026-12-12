---
title: Keep your catalog between runs
order: 3
challenge: integrations-keep-data
---

Open Bazaar after a restart and the catalog looks like it did before. Did PostgreSQL keep the data, or did `ProductStore` just seed the same rows again? With the AppHost we have so far, it's the latter. We need an edit that wasn't in the seed to tell the difference.

## Give the data its own lifetime

A container has a writable filesystem, but that isn't where you want to keep a local catalog you've spent time setting up. When Aspire replaces the container, that filesystem goes with it. A data volume belongs to the container runtime, outside the container. The next PostgreSQL container can mount the same volume and pick up the rows already there.

Put `WithDataVolume()` on the PostgreSQL **server**. It picks the mount path for the PostgreSQL image. `catalogdb` is one database inside the server, not a container with a filesystem of its own.

You can also keep the container itself running when you restart the AppHost:

```csharp
var postgres = builder.AddPostgres("postgres")
    .WithLifetime(ContainerLifetime.Persistent);
```

This changes the container's lifetime, not the data's. If the container has to be replaced, persistence alone won't save what's on its writable filesystem. A volume can do that even with the default session lifetime. Use both for Bazaar. Don't give Redis a volume here: a cold response cache is fine, and sometimes it's exactly what you want when debugging.

## Open the database from the dashboard

While you're editing the `postgres` resource, attach pgweb. It runs as a separate container, and Aspire adds a bookmark for each database declared on the server. You don't have to copy the password into another tool. This is a local inspection tool, not a database UI you need to expose with your app.

The docs cover [data volumes](https://aspire.dev/fundamentals/persist-data-volumes/) and [PostgreSQL hosting options](https://aspire.dev/integrations/databases/postgres/postgres-host/), including pgweb.

## Try it

Run `aspire run`. In the dashboard, open **Manage (pgweb)** on `postgres` and select the `catalogdb` bookmark. Try an edit you can spot after a restart:

```sql
UPDATE products SET price = 43.50 WHERE id = 5;
```

Stop and rerun the AppHost. Query the row again in pgweb or open `/products/5` on the API. Use the detail endpoint, not the cached list. The price should be `43.50`, not the `42.00` from the seed. This shows the edit survived the restart; the volume is what also keeps it through container replacement.

Stop the app and run `aspire-academy check` to check the volume and the admin resource.
