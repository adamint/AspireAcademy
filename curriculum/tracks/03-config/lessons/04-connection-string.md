---
title: Connect to an existing reporting database
order: 4
challenge: config-connection-string
---

Bazaar starts its own catalog database. The reporting team already runs a different PostgreSQL database, with its own credentials and backups. Don't add another `AddPostgres` for it. Model the connection string and give the API a reference to it.

## Keep the database where it is

The AppHost needs two things: a secret input for the supplied connection string, and a named resource that consumers can reference. For an existing billing database the pattern looks like this:

```csharp
using Aspire.Hosting.ApplicationModel;

var billingDsn = builder.AddParameter("billing-dsn", secret: true);
var billing = builder.AddConnectionString(
    "billing", ReferenceExpression.Create($"{billingDsn}"));
```

Use `reporting-dsn` and `reporting` for Bazaar. The expression carries the parameter reference instead of reading its value while you're declaring the AppHost. When `api` references `reporting`, Aspire supplies `ConnectionStrings__reporting` to the API. Compare that with `catalogdb`: both are references, but only the catalog reference points to a database Aspire runs. Keep that reference and its wait.

There's also a shorter `AddConnectionString("billing")` overload if the AppHost already receives `ConnectionStrings:billing` as configuration. Here we're passing our own secret parameter into the expression overload so it's clear which input the reporting string comes from. See [external parameters and connection strings](https://aspire.dev/fundamentals/external-parameters/).

## Open the connection on request

In `Bazaar.Api`, `config.GetConnectionString("reporting")` reads that injected value. Add a development-only route that opens a separate Npgsql connection and calls `select current_database()`. The result tells you which database answered, without putting the connection string in the response. Don't reuse the catalog data source, and don't connect to reporting during startup. A reporting outage shouldn't stop the store from listing products.

## Try it

If you have a PostgreSQL test database, set the connection string in AppHost user secrets:

```bash
aspire secret set Parameters:reporting-dsn --apphost Bazaar.AppHost/Bazaar.AppHost.csproj
aspire run
```

Use a test connection string when prompted, not a production credential. You'll also need the fake `payments-key` from the previous lesson if you haven't set it. Once the API is healthy, run `curl http://localhost:5310/reporting/database` and check that the response names the database you configured. `/products` should still use Bazaar's own catalog.

No test database handy? Run `aspire-academy check` anyway. It uses a placeholder and checks the connection string resource, secret parameter and reference without connecting to a database.
