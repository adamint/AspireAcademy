---
title: Pass an API key without committing it
order: 3
challenge: config-secrets
---

Give only `api` the payments key. `secret: true` marks the parameter as sensitive; it doesn't restrict where you can inject it or stop the receiving process from logging it. Pass the parameter itself to `api` and leave the web app and worker out of it.

Make `/payments/configured` Development-only and return a presence check, never the value. If you need a fake key for a manual run, set it on the AppHost, not on the API:

```bash
aspire secret set Parameters:payments-key --apphost Bazaar.AppHost/Bazaar.AppHost.csproj
```

Enter a fake value when prompted. Local user secrets aren't encrypted. See [external parameters](https://aspire.dev/fundamentals/external-parameters/) and [`aspire secret set`](https://aspire.dev/reference/cli/commands/aspire-secret-set/).

Run `aspire-academy start config-secrets` in the same workspace. Use `aspire-academy check` when ready; it supplies its own fake key, so you don't need to set anything first. Would renaming the variable on the worker make it OK to give the worker the key?
