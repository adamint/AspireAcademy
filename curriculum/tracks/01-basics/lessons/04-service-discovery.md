---
title: Service discovery
order: 4
challenge: basics-service-discovery
---

Replace the fixed API address so the storefront still works when the API's port changes.

Remove `ApiBaseUrl` from `Bazaar.Web/appsettings.json` and set the named `api` client's base address to `new Uri("https+http://api")` in `Bazaar.Web/Program.cs`. The scheme list prefers HTTPS if an HTTPS endpoint is configured for `api`, otherwise it uses an HTTP endpoint. It doesn't retry a failed HTTPS request over HTTP.

In `Bazaar.AppHost/AppHost.cs`, add `.WithReference(api)` and `.WaitFor(api)` to `web`. They solve different problems:

- `WithReference(api)` gives `web` the API's endpoint configuration, such as `services__api__http__0`. The [configured client](/tracks/basics/03-service-defaults/) resolves the logical name `api` from it.
- `WaitFor(api)` gates `web` startup on `api` running, passing any registered health checks, and finishing its ready event. It doesn't supply an address or protect `web` from a later API failure. Don't wait for completion: the API is meant to keep running.

The logical address works wherever the environment supplies a resolvable endpoint for `api`.

## Try it

Run `aspire-academy check`. It loads the storefront, renames one product through the starter's Development-only API route, then loads the storefront again. Could it pass both page checks if the web app rendered a copy of the seed data?
