---
title: Give the catalog a PostgreSQL database
order: 1
challenge: integrations-postgres
---

Change a product's price in PostgreSQL and make both Bazaar routes show the edit without restarting the API.

`postgres` is the server container. `catalogdb` is a database inside it. Aspire creates the database when the server becomes ready. Use `catalogdb` for the API's [reference and startup wait](/tracks/basics/04-service-discovery/): its connection string selects the catalog database, not just the server.

In the API, `builder.AddNpgsqlDataSource("catalogdb")` registers a pooled data source. The supplied `ProductStore` borrows a connection for each operation instead of sharing one open connection across requests. Initialize the store before serving requests. It creates the table and seeds it only if empty.

Run `aspire-academy check`. It changes product 5's price through the supplied Development route, then reads the list and detail. A copy of the seed can look right until that edit.
