---
title: Fix the request from the browser
order: 1
xp: 20
challenge: polyglot-vite-frontend
---

The storefront loads, but `/api/products` returns 404. Compare that request in **Network** with the route in `Bazaar.Api/Program.cs`. Fix `Bazaar.Storefront/vite.config.ts` without changing the browser URL or the API routes.

`AddViteApp` passes the allocated target port to the Vite dev script. The discovery address is available to that **server process**, not to the browser. The browser only needs its own origin; changing the proxy target doesn't change the path it forwards.

<div class="predict">

**Predict:** The dev proxy works. You build the browser files and serve them from a static host. What handles `/api/products/1`?

<details><summary>Check your answer</summary>

Nothing forwards it unless the production host or gateway has a rule for that path. Dev-prod parity means keeping the public request contract the same even if a different process serves it. Vite's dev proxy isn't exported with the static files; see [JavaScript deployment options](https://aspire.dev/deployment/javascript-apps/).

</details>
</div>

Run `dotnet .academy/academy.cs check`. It changes a price and reads it through both storefront paths. This checks the client-facing route locally, not the production ingress.
