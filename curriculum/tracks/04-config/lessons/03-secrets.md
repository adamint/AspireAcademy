---
title: Pass an API key without committing it
order: 3
xp: 20
challenge: config-secrets
---

Declare the input in the AppHost, but keep the value out of the repo. Only `api` needs to see it; a process that never receives the key can't leak it in a settings dump. Dashboard masking, process access, and application logging are separate controls.

<div class="predict">

**Predict:** The dashboard masks the key. Does that also hide it from the worker or from the API's startup logs?

<details><summary>Check your answer</summary>

No. The worker receives it if you wire it there, and an API that logs the key still writes it to its logs. Mark it sensitive, inject it only where needed, and don't log values.

</details>
</div>

For a manual run, set a fake value on the AppHost. Omitting the value from the command prompts for it, so it doesn't go in shell history:

```bash
aspire secret set Parameters:payments-key --apphost Bazaar.AppHost/Bazaar.AppHost.csproj
```

Local [user secrets](https://aspire.dev/reference/cli/commands/aspire-secret-set/) are not encrypted; use your deployment's secret store outside local development. This key is optional because the catalog can start without payments. The [reporting lab](/tracks/config/04-connection-string/) deals with optional inputs and runtime failure separately.

Run `dotnet .academy/academy.cs check`; it tests the exact response with a populated key and again with whitespace.
