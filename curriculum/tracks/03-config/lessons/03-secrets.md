---
title: Pass an API key without committing it
order: 3
challenge: config-secrets
---

Give only `api` the payments key. `secret: true` marks the parameter as sensitive; it doesn't restrict who gets it or stop a process from logging it. Mark it `AsOptional()` so a missing key doesn't keep the catalog offline locally. Aspire 17.0.1's manifest publisher doesn't support optional inputs.

Make `/payments/configured` Development-only and return a presence check, never the value. If you need a fake key for a manual run, set it on the AppHost, not on the API:

```bash
aspire secret set Parameters:payments-key --apphost Bazaar.AppHost/Bazaar.AppHost.csproj
```

Enter a fake value when prompted. Local user secrets aren't encrypted. See [external parameters](https://aspire.dev/fundamentals/external-parameters/) and [`aspire secret set`](https://aspire.dev/reference/cli/commands/aspire-secret-set/).

Run `aspire-academy start config-secrets` in the same workspace. When ready, run `aspire-academy check`; it tests the status with a fake key and again with a blank one.
