# Bazaar

A small store: `Bazaar.Api` serves the product catalog and `Bazaar.Web` renders it. This workspace starts where Basics left off: both services run through the AppHost.

```bash
aspire run
```

Follow the dashboard link, then open the current `web` endpoint from Resources. Run `aspire-academy task` to see the fault in this workspace.

The app has no container resources. `aspire-academy check` still expects a running Docker or Podman daemon for its runtime preflight.
