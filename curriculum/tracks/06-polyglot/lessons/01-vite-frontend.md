---
title: Run the Vite storefront
order: 1
challenge: polyglot-vite-frontend
---

Bazaar already has a web front end. Add a second one in `Bazaar.Storefront`, a small Vite app that displays the same catalog. Keep the original `web` resource running. That's useful when you're replacing a front end a page at a time and still need the old one for comparison.

## Let Aspire start Vite

The starter includes `package.json`, `vite.config.ts`, and a page written in plain TypeScript. You'll need Node.js 20.19+ or 22.12+ on a supported Node.js release, and npm. You don't need to start Vite in another terminal.

Install [`Aspire.Hosting.JavaScript`](https://aspire.dev/integrations/frameworks/javascript/) in the AppHost at version `17.0.1`. `AddViteApp` takes a resource name and a path to the directory containing `package.json`, relative to the AppHost. When you run Aspire, it uses npm to install packages and runs the project's `dev` script. It also creates an HTTP endpoint and passes the assigned port as `PORT`. Vite reads that port in its config. Don't add another HTTP endpoint just to mark the first one external.

## Keep the API address out of the browser

The page calls `fetch('/api/products')`. That's a relative URL, so the browser sends the request to the same origin that served the page. Vite's dev server receives it, strips the `/api` prefix, and forwards `/products` to Bazaar's API. There's no cross-origin request for the browser to make, so no CORS change is needed for this setup.

The proxy target comes from the AppHost:

```typescript
const api = process.env.services__api__http__0;
```

Read that line as “the first HTTP endpoint on the resource named `api`.” `WithReference` on the storefront supplies the value. `WaitFor` does a different job: it holds the storefront until the API is ready, but it doesn't pass the API address. You'll use both here. The Vite server reads the variable itself; you don't need to expose it to the page with a `VITE_` prefix.

This only sets up the dev loop. Vite's proxy won't be there when you serve the built HTML and JavaScript. [Plan where those files and API routes will live](https://aspire.dev/deployment/javascript-apps/) before deploying the storefront.

## Try it

Run `aspire run` and open the `storefront` endpoint in the dashboard. Look for Walnut desk organizer. In your browser's network panel, check that `/api/products` returns JSON from the storefront's origin. If the page loads but the catalog doesn't, check the storefront's console logs and whether its API reference is present.

Run `aspire-academy check` when the wiring is in place. The check reads the AppHost model, so it doesn't start the storefront or run npm.
