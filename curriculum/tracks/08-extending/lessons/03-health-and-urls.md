---
title: Show when the preview inbox is ready
order: 3
challenge: extending-health-and-urls
---

Keep **Clear inbox** disabled until Mailpit can use its message store. The catalog should still start if the preview inbox is down.

```bash
aspire-academy start extending-health-and-urls
```

## Probe one path, link to another

Mailpit's [`/readyz`](https://mailpit.axllent.org/docs/integration/healthchecks/) checks startup and storage; `/livez` returns 200 once HTTP answers. Use `WithHttpHealthCheck("/readyz", endpointName: "http")` on `mail`. This probes the HTTP inbox, not SMTP delivery.

Use `WithUrlForEndpoint("http", ...)` to set the existing link's `DisplayText` to `Preview inbox`. Leave the URL alone. The AppHost should request `/readyz`; a person should land on `/`.

## Use the probe result

The default HTTP command policy allows Running and RuntimeUnhealthy. Adding a probe doesn't change that policy. Set `HttpCommandOptions.UpdateState` to return `ResourceCommandState.Enabled` only when `ResourceSnapshot.State?.Text` is `KnownResourceStates.Running` and `ResourceSnapshot.HealthStatus` is `HealthStatus.Healthy`. Leave the API's startup policy alone.

Run `aspire-academy check`. Would a green health check still be useful if the command ignored it? Try removing `UpdateState` to see which checks stay green.
