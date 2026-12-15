# Bazaar

A small store: `Bazaar.Api` serves the product catalog and `Bazaar.Web` renders it. This track starts where Basics left off: both services run through the AppHost.

```bash
aspire run
```

Follow the dashboard link, then open the current `web` endpoint from Resources. Run `dotnet ../.academy/academy.cs task` to see the fault in this folder.

The app has no container resources. `dotnet ../.academy/academy.cs check` still expects a running Docker or Podman daemon for its runtime preflight.
