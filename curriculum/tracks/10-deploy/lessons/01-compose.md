---
title: Publish Bazaar for Docker Compose
order: 1
challenge: deploy-compose
---

Publish Bazaar so a browser can reach `web` without giving `api` a host port. Add `Aspire.Hosting.Docker` version `17.0.1` to `Bazaar.AppHost`, then register the target:

```csharp
builder.AddDockerComposeEnvironment("compose");
```

Keep the `web` → `api` reference. The storefront reaches the API inside the Compose network. Keep `postgres` in both models, but add its `pgweb` browser only when `builder.ExecutionContext.IsRunMode` is true. The Docker exporter already skips pgweb; the branch keeps it out of the publish model itself.

## Inspect the file, not just the model

`aspire publish` generates files without building app images or starting containers. `aspire deploy` runs the Compose deployment pipeline: it generates the files, resolves inputs, builds images and starts the stack. It doesn't need a prior publish. Use [publish for this review](https://aspire.dev/deployment/docker-compose/).

From your Bazaar workspace, run `aspire-academy start deploy-compose`, make the changes, then:

```bash
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/compose
aspire-academy check
```

Open `aspire-output/compose/docker-compose.yaml`. Compare `ports` on `web` with `expose` on `api`: how would a browser reach the former, and why doesn't the latter need a host port? Check that `pgweb` isn't a service. The checker reads the publish model; it doesn't generate or inspect this file.
