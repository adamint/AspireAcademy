---
title: Parameters
order: 5
challenge: basics-parameters
---

Let each deployment set the storefront's `<h1>` without rebuilding `Bazaar.Web`.

Declare `var storeName = builder.AddParameter("store-name");` in the AppHost. Supply a local value in `Bazaar.AppHost/appsettings.json`, alongside the existing settings:

```json
"Parameters": {
  "store-name": "Bazaar"
}
```

Chain `.WithEnvironment("Store__Name", storeName)` onto `web`. The app reads `Store:Name`; the environment variable uses `__` to separate those two parts of the key. Pass the parameter resource, not a copy of the local value.

If the value is missing, Aspire can prompt when an interaction service is available. Don't rely on a prompt in unattended runs.

## Try it

Run `aspire-academy check`. It supplies a different store name and checks the rendered heading. The local `"Bazaar"` value should still work when no override is supplied.
