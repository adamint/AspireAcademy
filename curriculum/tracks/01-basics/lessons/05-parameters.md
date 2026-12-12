---
title: Parameters
order: 5
challenge: basics-parameters
---

Some settings belong to the deployment rather than the code: a store name, an API key, a feature flag. Aspire models those as **parameters**. You declare them in the AppHost and give them values per environment.

## Declare one

```csharp
var storeName = builder.AddParameter("store-name");

builder.AddDotnetProject("web", "../Bazaar.Web/Bazaar.Web.csproj")
    // ...
    .WithEnvironment("Store__Name", storeName);
```

The web app already reads `Store:Name` from configuration, and `Store__Name` is how you spell that as an environment variable. So the web app doesn't change at all.

## Give it a value

Parameters read from the AppHost's configuration under `Parameters`. For local development, put a value in `Bazaar.AppHost/appsettings.json`:

```json
{
  "Parameters": {
    "store-name": "Bazaar"
  }
}
```

If there's no value, `aspire run` doesn't just fail. The dashboard asks you for one and can save it to user secrets. Try deleting the value once to see it.

When you deploy, the same parameter becomes a deployment input. That's where this pays off: the code says "web needs a store name", and each environment decides what it is.

For secrets, pass `secret: true`:

```csharp
var paymentKey = builder.AddParameter("payment-key", secret: true);
```

Secret values are masked in the dashboard and stored as secrets when you deploy.

## Try it

Change the value, restart with `aspire run` and reload the page. Then:

```bash
aspire-academy check
```

The grader sets `store-name` to its own value and checks that the page shows it, so a hardcoded name won't pass. That's the end of the basics track. Bazaar is an Aspire app now, and the next track gives it a real database and cache.
