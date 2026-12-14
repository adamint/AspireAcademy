---
title: Test an AppHost parameter override
order: 3
challenge: testing-config-in-tests
---

Test that the AppHost parameter reaches the storefront heading. Run `aspire-academy start testing-config-in-tests` in your Bazaar workspace.

The configured default and `web`'s fallback are both `Bazaar`. Asserting only `<h1>Bazaar</h1>` won't tell you whether the binding works. Assert the default first, then change the AppHost parameter and request the same page again.

## Override the input, not the consumer

Setting `Store__Name` directly on `web` would bypass the binding you're trying to test. The supplied helper changes the AppHost's `store-name` resource, stops `web`, and waits for its replacement to be healthy. The API and its dependencies keep running.

```csharp
await StoreNameTestSupport.UpdateAsync(fixture.App, "Harbor Market");
```

Keep both assertions in the same fact so the default assertion doesn't depend on test order. The earlier facts don't assert the store name.

## Try it

Assert `<h1>Harbor Market</h1>` on the override's home page and run `aspire-academy check`. It tries a broken binding that forwards the custom name to the browser title but not the heading.
