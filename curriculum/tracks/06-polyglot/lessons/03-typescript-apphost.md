---
title: Compare a TypeScript AppHost
order: 3
---

What has to stay the same if you move the recommendations wiring to `apphost.mts`?

```csharp
var recommendations = builder.AddUvicornApp("recommendations", "../recommendations", "main:app")
    .WithPip();
var api = builder.AddDotnetProject("api", "../Bazaar.Api/Bazaar.Api.csproj")
    .WithReference(recommendations);
```

```typescript
import { createBuilder } from './.aspire/modules/aspire.mjs';

const builder = await createBuilder();
const recommendations = await builder
  .addUvicornApp('recommendations', '../recommendations', 'main:app')
  .withPip();
await builder
  .addDotnetProject('api', '../Bazaar.Api/Bazaar.Api.csproj')
  .withReference(recommendations);
```

These are excerpts, not replacement AppHosts. Aspire generates the TypeScript SDK from the integrations in `aspire.config.json`; don't edit `.aspire/modules/`. The [TypeScript AppHost](https://aspire.dev/app-host/typescript-apphost/#supported-nodejs-engine) supports Node.js 20.19+ on the 20.x line, 22.13+ on 22.x, or 24 and newer. That's separate from what the Vite package requires.

No migration is required; `aspire-academy check` still uses the C# AppHost. Read the two excerpts as graphs. Which edge injects the Python address? Which edge would you leave out so the catalog can start without Python?
