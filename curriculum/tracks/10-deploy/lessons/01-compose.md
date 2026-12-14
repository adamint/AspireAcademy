---
title: Publish Bazaar for Docker Compose
order: 1
xp: 20
challenge: deploy-compose
---

In the generated `docker-compose.yaml`, `web.ports` is the route in from a browser. `api.expose` describes an internal container port; it doesn't bind a host port. If you see `api.ports`, the release has a second ingress even if `web` still works. Check the file, not just the call that marked the endpoint external.

```bash
aspire-academy start deploy-compose
```

In the workspace printed by `start`, make the AppHost changes in the challenge, then generate the file:

```bash
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/compose
```

## Follow the graph into the file

`aspire run` builds the run model: that's where a developer needs pgweb. `aspire publish` and `aspire deploy` both build the publish model (`builder.ExecutionContext.IsPublishMode`); their pipeline steps differ. A resource added inside `IsRunMode` isn't in that second graph. Use the branch for local tools, not for a reference a deployed service needs.

The [Docker Compose publisher](https://aspire.dev/deployment/docker-compose/) comes from `Aspire.Hosting.Docker` (already pinned to 17.0.1 in the starter). `AddDockerComposeEnvironment` selects the publisher. A [manifest](https://aspire.dev/deployment/overview/) describes the resource graph; it isn't a running stack or the same file as the publisher's Compose output. For a service with its own Dockerfile, `PublishAsDockerFile()` opts that project into Dockerfile-based image builds rather than the SDK's default container build.

| What the AppHost models | What to inspect in Compose |
|---|---|
| An external HTTP endpoint | A `ports` entry on `web`, none on Bazaar's internal services |
| `catalogdb`, a logical database on `postgres` | A DSN pointing to `postgres`; no `catalogdb` container |
| Startup dependencies | `depends_on` and its condition. `service_started` doesn't mean ready. |
| A database data volume | A named mount for PostgreSQL, separate from the disposable container |

Read `ComposeReadiness.cs` next to the file it produces. `WaitFor(catalogdb)` also adds a wait on its parent, `postgres`. After Aspire translates that graph, `ConfigureComposeFile` adds the database name and a TCP health probe: PostgreSQL's initialization server listens on a Unix socket first. Look for `service_healthy` under **both** database clients. This is dev/prod parity at the contract level: the same clients need a usable database, even though a different tool starts it. Keep the data in a named volume so replacing the process doesn't replace its data.

<div class="predict">

**Predict:** A CI job may write an artifact for review but must not change any running containers. Is `aspire deploy -o ./preview` safe?

<details><summary>Check your answer</summary>

No. The output path changes where files are written, not which steps run. `publish` emits the Compose inputs without starting containers; `deploy` builds images, resolves inputs and runs Compose.

</details>
</div>

Pass `--list-steps` to `aspire publish` and `aspire deploy` with the same `--apphost` to compare their steps without running them.

Run `aspire-academy check`. Trace a failing check to either the publish model or a path in the emitted file before changing the AppHost again.
