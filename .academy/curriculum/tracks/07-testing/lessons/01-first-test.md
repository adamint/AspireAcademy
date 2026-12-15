---
title: Test the Bazaar storefront
order: 1
xp: 150
challenge: testing-first-test
---

Make the storefront test fail when the page loads without its seeded product. A 200 only proves that the handler returned a response; reading the product on the page exercises the path from PostgreSQL through the API.

## Control the starting state

**Deterministic tests** control the inputs that would vary between runs. Keep real PostgreSQL, but start with a fresh catalog. Otherwise the same test can pass on a clean machine and fail on yours because you changed a price or deleted a product yesterday.

<div class="predict">

**Predict:** The test gets a new PostgreSQL container but mounts yesterday's named catalog volume. Which data does the test read?

<details><summary>Check your answer</summary>

The existing catalog. Replacing the container doesn't replace the named volume, and Bazaar doesn't reseed a nonempty catalog.

</details>
</div>

## Start the app once

[`DistributedApplicationTestingBuilder`](https://aspire.dev/testing/manage-app-host/) gives the fixture the app model before startup. That's where you can inspect the database's mounts before anything writes to them and omit a resource the test never calls. Leave the normal AppHost topology alone.

Starting the AppHost doesn't mean the storefront is ready. Bound the readiness wait and get the client by resource name so the test uses this run's allocated endpoint, not a port copied from `launchSettings.json`. Dispose the app even if the wait fails; otherwise a failed test can leave the next run to contend with it.

## Try it

Run `dotnet .academy/academy.cs check`. If both Bazaar and the copy with a missing product pass, look at what your assertion actually reads.
