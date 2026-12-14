---
title: Test the Bazaar storefront
order: 1
challenge: testing-first-test
---

Write a test that fails if the home page loads but `Walnut desk organizer` is missing. That row goes from PostgreSQL through the API to the storefront; the test should exercise that whole path.

In your Bazaar workspace, run `aspire-academy start testing-first-test`. The supplied `Bazaar.Tests` project uses xUnit v2 and references the AppHost. Run Docker for the real backing services, not a separate copy of Bazaar.

## Keep development data out of the test

The Integrations snapshot mounts a named PostgreSQL volume. Keep that for normal runs. Put only `WithDataVolume()` behind `builder.Configuration.GetValue("Bazaar:PersistCatalog", true)`, so the test can use a session-scoped database without that volume. The test still needs `postgres` and `catalogdb`.

## Start once, then wait for `web`

Expose the AppHost's entry point by adding `public partial class Program { }` at the end of `AppHost.cs`. In `BazaarFixture.StartAsync`, accept extra AppHost arguments and put the catalog opt-out last:

```csharp
var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Program>(
    [.. args, "--Bazaar:PersistCatalog=false"], cancellationToken);
appHost.Resources.Remove(appHost.Resources.Single(resource => resource.Name == "worker"));
var app = await appHost.BuildAsync(cancellationToken);
await app.StartAsync(cancellationToken);
await app.ResourceNotifications.WaitForResourceHealthyAsync("web", cancellationToken);
```

The catalog doesn't depend on the order worker. Remove it from the test builder, not the AppHost, so normal runs still start it.

`StartAsync` on the app starts orchestration; it doesn't mean `web` can serve requests yet. Give startup and the readiness wait a deadline. To guard against a stale volume, inspect the `postgres` annotations on the test builder and fail before starting if you find a named mount or persistent lifetime.

Use `IAsyncLifetime` to call the helper in `InitializeAsync` and dispose the app in `DisposeAsync`. Dispose the built app on startup failure too. `IClassFixture<BazaarFixture>` shares that instance within `BazaarTests`, not across every class. Use `app.CreateHttpClient("web")` to get the endpoint allocated for this run rather than copying a development port.

## Try it

Run `aspire-academy check`. It runs your tests against Bazaar, then against a copy that still returns 200 but leaves the product off the page. Does your assertion tell those two responses apart?
