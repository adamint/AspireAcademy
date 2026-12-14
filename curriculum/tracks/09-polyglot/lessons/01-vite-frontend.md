---
title: Fix the request from the browser
order: 1
challenge: polyglot-vite-frontend
---

```bash
aspire-academy start polyglot-vite-frontend
```

The `storefront` page loads, but its catalog doesn't. Compare `fetch('/api/products')` in `Bazaar.Storefront/main.ts` with the route in `Bazaar.Api/Program.cs`. Where is `/api` supposed to come off the path?

The browser sends `/api/products` to the Vite origin. The **Vite server** reads Aspire's `services__api__http__0` value and forwards the request. The browser doesn't need that address or a CORS exception. `AddViteApp` already runs `npm run dev` with Aspire's allocated target port.

Fix the forwarding in `Bazaar.Storefront/vite.config.ts`, then run `aspire-academy check`. It changes a product price and reads the catalog through the Vite endpoint. If you have the page open, look in **Network**: the request should stay on the storefront origin.

The production build doesn't include Vite's dev proxy. If you deploy the built files to a static host, what will handle `/api/products` there?
