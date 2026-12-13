---
title: Fix a missing TypeScript AppHost method
order: 3
---

You copy the storefront registration into `Bazaar.TypeScript/apphost.mts`, but TypeScript says `addViteApp` doesn't exist. `Bazaar.AppHost.csproj` already references `Aspire.Hosting.JavaScript`. Why doesn't that help?

```typescript
import { createBuilder } from './.aspire/modules/aspire.mjs';

const builder = await createBuilder();
await builder.addViteApp('storefront', '../Bazaar.Storefront');
```

Each AppHost has its own integrations. For TypeScript, put `"Aspire.Hosting.JavaScript": "17.0.1"` in the `packages` section of `Bazaar.TypeScript/aspire.config.json`. Aspire generates `.aspire/modules/aspire.mts` from that file; don't patch the generated SDK.

If you have both AppHosts, regenerate the SDK for the TypeScript one explicitly:

```bash
aspire restore --apphost Bazaar.TypeScript/apphost.mts
```

Look for `addViteApp` in the generated SDK. If it's still missing, which AppHost's package list did you change, and which AppHost did you restore? You don't need to scaffold a second AppHost for this exercise; compare the inputs in the [TypeScript AppHost docs](https://aspire.dev/app-host/typescript-apphost/#add-and-restore-integrations). The challenges still use the C# AppHost.
