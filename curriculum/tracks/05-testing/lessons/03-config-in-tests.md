---
title: Test an AppHost parameter override
order: 3
challenge: testing-config-in-tests
---

Bazaar's storefront uses the store name from the AppHost. There's a catch: both the AppHost default and the storefront's fallback are `Bazaar`. A test that looks for `Bazaar` passes even if you delete the environment variable wiring. Use a different name in the test so you can tell whether the setting actually made it across.

## Override the parameter at the AppHost

The default lives at `Parameters:store-name` in AppHost configuration. The AppHost reads it with `AddParameter("store-name")` and passes it to `web` via `WithEnvironment("Store__Name", storeName)`. The storefront reads `Store:Name`. Those names are different because one is the AppHost's parameter key and the other is the consuming service's configuration key.

Pass the override when you **create** the testing builder, before it builds the model. AppHost command-line arguments can override a setting from `appsettings.json`. For example, `--Parameters:store-name=Night Market` would be one element in the builder's argument array. Don't add shell quotes inside the C# string. When you pass an array directly, the space is already part of that element.

It would also be possible to replace the environment variable on the `web` resource in a test. That's useful if all you want to test is the storefront's handling of a setting. Here we want to verify the AppHost wiring too, so start the test one step upstream, at the parameter.

## Give the override its own AppHost

The other three facts share a fixture. Leave that instance alone: the `web` process already got its environment when it started. Use the fixture's startup method to start a separate app with the override, and use `await using` to dispose that app in the test. Keep the test-only catalog persistence opt-out in both runs. The supplied test project runs test classes serially so the two AppHosts don't start at the same time.

Wait for `web`, request the page, and assert the heading, not just a word in the HTML. This distinguishes what the shopper sees from a value that only made it into the page title. The prior tests will still exercise Bazaar with its usual configuration.

See [Advanced testing scenarios](https://aspire.dev/testing/advanced-testing-scenarios/) for other ways to configure an AppHost in a test.

## Try it

Run `aspire run` and check that the storefront still says `Bazaar`. Stop it and run `dotnet test Bazaar.Tests --filter FullyQualifiedName~StoreNameTests` for just the override test. Try removing the argument and rerun it: the heading should no longer match. Restore the argument, run the full test project, then run `aspire-academy check`.
