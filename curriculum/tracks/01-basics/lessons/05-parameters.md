---
title: Parameters
order: 4
xp: 20
challenge: basics-parameters
---

Make preview and production show different store names in the storefront heading without rebuilding `Bazaar.Web`.

**Config belongs outside the build.** The AppHost input and the service setting are separate: `Parameters:store-name` is an input to the model; `Store__Name` is the environment variable the model passes to `web`. The web app's configuration provider treats `__` as `:`, so the app still reads `Store:Name`. A value copied into code breaks the link between configuration and what the app serves.

For a password, declare a [secret parameter](https://aspire.dev/fundamentals/external-parameters/) with `secret: true` to mark the value sensitive. That flag doesn't encrypt a value you put in `appsettings.json`. See [Secrets](/tracks/config/03-secrets/) for storage. For unattended runs, supply required values up front: Aspire can prompt for missing values only when interaction is available.

<div class="predict">

**Predict:** Both environments start from the same build. The AppHost receives a preview override, but `Store__Name` on `web` is still a literal `Bazaar`. Which name renders?

<details><summary>Check your answer</summary>

`Bazaar`. Declaring an input doesn't inject it. `web` still gets the literal value, so the AppHost override never reaches `Store:Name`.

</details>
</div>

Run `dotnet .academy/academy.cs check`. It overrides the store name with one containing `&` and checks the heading, not just the browser tab title.
