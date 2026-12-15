---
title: Service discovery
order: 3
xp: 20
challenge: basics-service-discovery
---

The storefront reads `localhost:5100` even when the API moved. Make `web` fetch the live catalog using the `api` resource name, and start `web` only when `api` is ready.

## Two dependencies

**Address.** `WithReference(catalog)` injects the catalog's HTTPS URL into the caller as `services__catalog__https__0`: service, scheme, index. The [configured resolver](/tracks/basics/03-service-defaults/) reads that configuration. It resolves `https+http://catalog` by choosing an available scheme in that order. This isn't DNS for C# project resources and isn't transport-failure fallback. See [service discovery](https://aspire.dev/fundamentals/service-discovery/).

**Startup.** `WaitForStart` gates on Running and ignores health. `WaitFor` also waits for registered health checks to pass and the ready event to finish. `WaitForCompletion` waits for the dependency to exit with the expected exit code (zero by default). A server that should keep accepting requests isn't a completion dependency.

<div class="predict">

**Predict:** `web` has the API endpoints in its environment, but a client created with `new HttpClient()` can't resolve the logical URL. Would adding a startup wait fix it? If the configured client selects HTTPS and rejects the certificate, does discovery try HTTP next?

<details><summary>Check your answer</summary>

No to both. The client needs the discovery handler that the factory adds. Scheme selection happens before the request; an invalid certificate doesn't tell discovery to try a different endpoint scheme.

</details>
</div>

<div class="predict">

**Predict:** `api` passed its readiness checks and `web` started. A new API version removes `/products` and returns `410`. Does `web` stop? Can it still render the live catalog?

<details><summary>Check your answer</summary>

The startup gate already opened, so `web` can stay alive while its request to `api` fails. A startup dependency isn't an availability guarantee. The caller still needs a runtime failure policy.

</details>
</div>

Run `dotnet .academy/academy.cs check`. It renames a product, then makes the catalog route unavailable. Compare the storefront's response with its liveness probe after the failure.
