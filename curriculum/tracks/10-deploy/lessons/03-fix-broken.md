---
title: Diagnose a worker that exits in Compose
order: 3
challenge: deploy-fix-broken
---

An order processed locally; in Compose the worker exits before subscribing, even when the broker is already up. Start with the generated config, not a longer wait.

```bash
aspire-academy start deploy-fix-broken
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/before
```

Put the `api` and `worker` service entries side by side. Use the clients registered in `Bazaar.Worker/Program.cs` to work out which environment entries the worker needs. Trace the difference back to the AppHost. Keep the API's working configuration as a control; you shouldn't need to edit either service.

## Check what didn't change

In Aspire 17.0.1, the [Compose exporter](https://github.com/microsoft/aspire/blob/v17.0.1/src/Aspire.Hosting.Docker/DockerComposeServiceResource.cs#L184-L208) emits `service_started` for a `WaitFor` dependency. That says the dependency started, not that it can accept connections. Repair the missing startup input first; this incident doesn't require a readiness change.

```bash
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/after
diff -u ./aspire-output/before/docker-compose.yaml ./aspire-output/after/docker-compose.yaml
aspire-academy check
```

Find the line that now lets the worker connect. Check that the waits and host ports didn't change.
