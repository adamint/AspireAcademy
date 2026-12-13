---
title: Connect to an existing reporting database
order: 4
challenge: config-connection-string
---

Give Bazaar a reporting connection without asking it to run the reporting database. The reporting team owns that server. Bazaar still owns `catalogdb`, and reporting failures shouldn't affect it.

Model `reporting` with the [expression overload of `AddConnectionString`](https://aspire.dev/reference/api/csharp/aspire.hosting/connectionstringbuilderextensions/methods/#addconnectionstring). The optional `reporting-dsn` secret is the **whole** connection string. An optional reference gives `api` `ConnectionStrings__reporting` when configured, without adding a server or blocking startup.

Read the reporting DSN in the Development-only `/reporting/database` handler. Open that connection and ask PostgreSQL `select current_database()`; don't return the `Database` field from the DSN. If reporting can't connect or run the query, return a generic 503 and leave the catalog alone.

Run `aspire-academy start config-connection-string` in the same workspace, then `aspire-academy check`. The grader clears the payments key and supplies an unreachable DSN. It checks that the catalog works, then points only reporting at two databases in its disposable PostgreSQL instance.
