---
title: Write the Bazaar AppHost in TypeScript
order: 3
---

The AppHost language doesn't have to match the language of any service it starts. Bazaar already has an API, a worker, a TypeScript storefront, and a Python service. You can describe that same graph in an `apphost.mts` without changing any of their source files.

## Keep both AppHosts

From the Bazaar workspace root, scaffold a second AppHost next to `Bazaar.AppHost`:

```bash
aspire new aspire-ts-empty --name Bazaar.TypeScript --output Bazaar.TypeScript --version 17.0.1
```

The template creates `apphost.mts` and `aspire.config.json`. In `Bazaar.TypeScript/aspire.config.json`, keep the generated settings and set the `packages` section to include:

```json
"packages": {
  "Aspire.Hosting.Dotnet": "17.0.1",
  "Aspire.Hosting.JavaScript": "17.0.1",
  "Aspire.Hosting.PostgreSQL": "17.0.1",
  "Aspire.Hosting.Python": "17.0.1",
  "Aspire.Hosting.RabbitMQ": "17.0.1",
  "Aspire.Hosting.Redis": "17.0.1"
}
```

Aspire generates `.aspire/modules/` from the integrations you install. Import from that directory, but don't edit the SDK. Copy `Bazaar.AppHost/appsettings.json` to `Bazaar.TypeScript/appsettings.json` to keep the development value of `store-name`.

## Translate the graph, not the services

Replace `Bazaar.TypeScript/apphost.mts` with this version of the graph:

```typescript
import { ContainerLifetime, createBuilder } from './.aspire/modules/aspire.mjs';

const builder = await createBuilder();

const storeName = await builder.addParameter('store-name');
const postgres = await builder.addPostgres('postgres')
  .withDataVolume()
  .withLifetime(ContainerLifetime.Persistent)
  .withPgWeb();
const catalogdb = await postgres.addDatabase('catalogdb');
const cache = await builder.addRedis('cache');
const messaging = await builder.addRabbitMQ('messaging');

const recommendations = await builder
  .addUvicornApp('recommendations', '../recommendations', 'main:app')
  .withUv()
  .withHttpEndpoint({ env: 'UVICORN_PORT' })
  .withHttpHealthCheck('/health');

const api = await builder.addDotnetProject('api', '../Bazaar.Api/Bazaar.Api.csproj')
  .withHttpHealthCheck('/health')
  .withReference(catalogdb).waitFor(catalogdb)
  .withReference(cache).waitFor(cache)
  .withReference(messaging).waitFor(messaging)
  .withReference(recommendations).waitFor(recommendations);

await builder.addDotnetProject('web', '../Bazaar.Web/Bazaar.Web.csproj')
  .withExternalHttpEndpoints()
  .withHttpHealthCheck('/health')
  .withReference(api).waitFor(api)
  .withEnvironment('Store__Name', storeName);

await builder.addDotnetProject('worker', '../Bazaar.Worker/Bazaar.Worker.csproj')
  .withReference(messaging).waitFor(messaging);

await builder.addViteApp('storefront', '../Bazaar.Storefront')
  .withExternalHttpEndpoints()
  .withReference(api).waitFor(api);

await builder.build().run();
```

The generated SDK calls the Aspire host over a local connection. That's why you `await` the builder and the calls that build the graph. Resource names, references, and wait relationships stay the same. For example, keeping `api` as the resource name means the storefront proxy still reads `services__api__http__0`.

## Try it

If the C# AppHost is running, stop it first. From the workspace root, run:

```bash
aspire run --apphost Bazaar.TypeScript/apphost.mts --isolated
```

Open the dashboard. Look for the same resources, open `storefront`, and call `/recommendations` on `api`. Keep the C# AppHost for `aspire-academy check`: the grader loads that project, not `apphost.mts`. This lesson isn't graded.

See [TypeScript AppHost](https://aspire.dev/app-host/typescript-apphost/) for how the CLI picks a runtime and generates the SDK.
