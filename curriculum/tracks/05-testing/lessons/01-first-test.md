---
title: Test the Bazaar storefront
order: 1
challenge: testing-first-test
---

Open Bazaar and you should see `Walnut desk organizer` on the home page. That one line has made a few trips: the storefront calls the API, the API queries PostgreSQL, and the storefront renders the result. A test for the HTML rendering code alone doesn't tell you whether those trips worked.

## Start Bazaar from a test

The starter includes `Bazaar.Tests`. It uses xUnit v2 with VSTest and references the AppHost project. `Aspire.Hosting.Testing` lets the test build and start the same AppHost you use locally. You don't need another Bazaar process running. You'll still need Docker: the API uses real PostgreSQL, Redis, and RabbitMQ.

The builder needs an AppHost entry-point type. Bazaar's AppHost uses top-level statements, so add `public partial class Program { }` at the end of `AppHost.cs`. The test project can now refer to `Program` through its project reference. Some Aspire templates generate a type in the `Projects` namespace instead; Bazaar uses its entry point directly.

Put startup and cleanup in an xUnit class fixture. The fixture implements `IAsyncLifetime`, starts the application in `InitializeAsync`, and disposes it in `DisposeAsync`. The test class uses `IClassFixture<BazaarFixture>` to get that instance. The core startup calls are:

```csharp
var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Program>(args, cancellationToken);
var app = await appHost.BuildAsync(cancellationToken);
await app.StartAsync(cancellationToken);
```

Keep build and start separate from the HTTP request: an AppHost can start before any particular resource is ready.

## Start with a clean catalog

In the last track you asked PostgreSQL to keep your data. That's useful when you're developing Bazaar, but a test of seeded rows shouldn't depend on yesterday's catalog. Keep persistence as the default, and let tests turn it off. Add `using Microsoft.Extensions.Configuration;` for `GetValue`. The condition in the AppHost looks like this:

```csharp
if (builder.Configuration.GetValue("Bazaar:PersistCatalog", true))
{
    // Attach the data volume, persistent lifetime, and pgweb here.
}
```

The server and database still exist when the setting is `false`. What changes is that the test gets session-scoped PostgreSQL without the named data volume. Pass the opt-out as an argument when creating the test builder. Don't change your normal development settings to run tests.

## Wait for the resource you call

Wait for `web` with `app.ResourceNotifications.WaitForResourceHealthyAsync(...)`. Give the wait a cancellation token with a deadline; a missing container image shouldn't make the test hang indefinitely. Then call `app.CreateHttpClient("web")`. It resolves the endpoint from this test run, so there's no port to copy from `launchSettings.json`. Check the response for the seeded product, not just a successful status.

See [Write your first test](https://aspire.dev/testing/write-your-first-test/) for the builder lifecycle.

## Try it

Run `aspire run` and open the storefront to confirm the product name. Stop that run, then run `dotnet test Bazaar.Tests`. Change the expected name to `Oak desk organizer` and rerun it. You should see an assertion failure, not a startup failure. Restore the correct name and run `aspire-academy check`.
