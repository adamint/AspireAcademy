---
title: Give Bazaar predictable endpoints
order: 1
challenge: config-endpoints
---

Pin the API address local scripts call, but leave the API's listening port alone. The active launch profile already supplies `http`; edit that binding rather than defining another one.

```csharp
.WithEndpoint("http", endpoint => endpoint.Port = 5310, createIfNotExists: false)
```

For this proxied binding, `Port` is where the Aspire proxy accepts requests. `TargetPort` is where the proxy sends them. `createIfNotExists: false` leaves the model unchanged if the name doesn't match.

Add `diagnostics` as a second HTTP binding on the same API. Mark it `ExcludeReferenceEndpoint` so `WithReference(api)` doesn't advertise `diagnostics` to `web`. Both bindings still serve `/products/5`; the name doesn't protect a route or make it admin-only.

Add HTTPS to the active web launch profile. `WithExternalHttpEndpoints()` marks existing bindings; it doesn't create one. Leave that setting on `web`, not `api`. See [inner-loop networking](https://aspire.dev/fundamentals/networking-overview/).

Run `aspire-academy start config-endpoints` and `cd` into the folder it prints. Keep that workspace for the rest of this track. Make the changes and run `aspire-academy check`. What does the check catch if the default reference still advertises `diagnostics`?
