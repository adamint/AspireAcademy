---
title: Connect to an existing reporting database
order: 4
challenge: config-connection-string
---

Give Bazaar a reporting connection without asking it to run the reporting database. The reporting team owns that server. Bazaar still owns `catalogdb`, and reporting failures shouldn't affect it.

Model `reporting` with the [expression overload of `AddConnectionString`](https://aspire.dev/reference/api/csharp/aspire.hosting/connectionstringbuilderextensions/methods/#addconnectionstring). The secret `reporting-dsn` parameter is the **whole** connection string. Don't rebuild it from guessed fields. Referencing `reporting` gives `api` `ConnectionStrings__reporting`; it doesn't add a server or a startup wait.

Read the reporting DSN in the Development-only `/reporting/database` handler. Open that connection and ask PostgreSQL `select current_database()`; don't return the `Database` field from the DSN. If reporting can't connect or run the query, return a generic 503 and leave the catalog alone.

Run `aspire-academy start config-connection-string` in the same workspace, then `aspire-academy check`. You don't need credentials or another server. The grader starts with an unreachable DSN, checks the catalog, then points only the reporting connection at two different databases in its disposable PostgreSQL instance.
