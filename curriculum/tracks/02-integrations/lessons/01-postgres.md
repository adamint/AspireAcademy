---
title: Give the catalog a PostgreSQL database
order: 1
challenge: integrations-postgres
---

`GET /products` reads an array in `Bazaar.Api/Program.cs`. Change a price and you have to change the code. Let's move those rows into PostgreSQL without making everyone on the team install a database by hand.

Start `integrations-postgres` in a fresh workspace. If you're reusing the workspace from the basics track, save any local changes you want to keep, then use `aspire-academy start integrations-postgres --reset`. Just switching challenges won't copy in the provided `ProductStore.cs`. You also need Docker running for this track.

## The server isn't the database

In the AppHost, the server resource runs the PostgreSQL container. The database resource names a database inside that server. One server can host several databases. Here's the pattern with an inventory database:

```csharp
var postgres = builder.AddPostgres("postgres");
var inventory = postgres.AddDatabase("inventorydb");
```

For Bazaar, use `catalogdb` and reference that resource from `api`. Referencing the server instead gives you its connection details, not the catalog database's connection string. It's an easy mistake to make when the server and database are two lines apart.

`WithReference` passes the connection string as configuration. In the API's environment, look for `ConnectionStrings__catalogdb`. `WaitFor` does something different: it holds back the API while Aspire brings the database up. The API needs both because it opens the database before it starts serving requests. Neither the port nor the password needs to go in the API's config files.

## Give the API a data source

The starter already references `Aspire.Npgsql`. The client registration takes the name of the connection to look up:

```csharp
builder.AddNpgsqlDataSource("catalogdb");
```

That registers an `NpgsqlDataSource`, which manages pooled connections. Register the provided `ProductStore` too. It uses the data source and opens a connection for each operation, rather than opening one connection and sharing it across requests.

Initialize the store once after building the app and before running it. It creates the table if needed and seeds it only if empty. That's enough for a local catalog; it isn't a migration system. Swap both product handlers over to the store, keeping the same URLs and the existing `404` for unknown IDs. The web app doesn't need to know where the products came from.

See [PostgreSQL hosting](https://aspire.dev/integrations/databases/postgres/postgres-host/) and [the PostgreSQL client integration](https://aspire.dev/integrations/databases/postgres/postgres-connect/) for package setup and connection options.

## Try it

Run `aspire run`. In the dashboard, watch `postgres` and `catalogdb` come up before `api`. Open the web app, or copy the API URL and append `/products`. Look for **Cast iron skillet**. It wasn't in the old array, so seeing it tells you more than a `200 OK` does.

Stop the app and run `aspire-academy check`. This check starts PostgreSQL and asks the API for that product.
