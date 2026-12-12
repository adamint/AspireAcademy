---
title: Publish Bazaar for Docker Compose
order: 1
challenge: deploy-compose
---

`aspire run` starts Bazaar on your machine. It doesn't tell Aspire where to put Bazaar when you want to ship it. Add a Docker Compose target to the AppHost and you can preview the services, ports, and configuration Aspire would hand to Compose. You don't need a cloud account, and you won't start the Compose stack in this track.

Start `deploy-compose` in a fresh workspace. It starts where the integrations track left off, with PostgreSQL, Redis, RabbitMQ, and an order worker. You don't need to copy changes from your previous workspace.

## Add a target, not a second app model

Add `Aspire.Hosting.Docker` version `17.0.1` to `Bazaar.AppHost`. This package gives the AppHost a new resource type: a Docker Compose environment. It represents the target for the existing services, not another service to run. On a different app it might look like this:

```csharp
builder.AddDockerComposeEnvironment("preview");
```

Use the environment name in the challenge for Bazaar. Don't put the environment behind a check for `IsRunMode`. The publish pipeline needs to see it to know what to generate. Keep the existing projects, containers, and references. You don't need a second list of services for Compose.

The storefront is the only Bazaar application service that needs an HTTP port reachable from outside the Compose network. Keep the external HTTP endpoint on `web`. The API stays internal, and the web app still reaches it through its existing reference. Users don't need a second address just to load the product list.

## Publish isn't deploy

`aspire publish` writes artifacts. The Compose target gives you `docker-compose.yaml` and a `.env` template. Images referenced by the file aren't built by this command. `aspire deploy` goes further: for Compose it resolves configuration, builds the app images, and starts the stack. It doesn't need a previous publish. Stick with publish here.

The same pattern applies to Azure Container Apps. In a separate AppHost targeting Azure instead of Compose, add `Aspire.Hosting.Azure.AppContainers` at the matching version and declare the target:

```csharp
builder.AddAzureContainerAppEnvironment("aca");
```

There, `aspire deploy` would use that environment to provision Azure resources and deploy the services. The target changes, but the references between Bazaar's services don't have to. That example is for comparison; leave Azure out of this workspace. See [Docker Compose deployment](https://aspire.dev/deployment/docker-compose/) and [Azure deployment](https://aspire.dev/deployment/azure/).

## Try it

```bash
aspire-academy start deploy-compose --dir bazaar-deploy
cd bazaar-deploy
```

Make the AppHost changes, then run `aspire publish -o ./compose-preview`. Open `compose-preview/docker-compose.yaml` and compare `web` with `api`. Look for a `ports` entry on the storefront and no published port on the API. `aspire run` still opens the storefront from the dashboard. Stop the local run before running `aspire-academy check`. The grader checks the publish model without running the app or generating artifacts.
