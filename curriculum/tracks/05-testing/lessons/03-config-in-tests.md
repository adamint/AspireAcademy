---
title: Test an AppHost parameter override
order: 3
challenge: testing-config-in-tests
---

Test that the AppHost parameter reaches the storefront heading. Run `aspire-academy start testing-config-in-tests` in your Bazaar workspace.

The configured default and `web`'s fallback are both `Bazaar`. Asserting only `<h1>Bazaar</h1>` won't tell you whether the binding works. Keep that default case in the existing fixture; start a second AppHost for the non-default case.

## Override the input, not the consumer

Pass the override when the helper creates the testing builder, before `BuildAsync`. It's one argument, including the space:

```csharp
await using var app = await BazaarFixture.StartAsync("--Parameters:store-name=Harbor Market");
```

Setting `Store__Name` directly on `web` would test the storefront, but not the AppHost binding. Changing the parent's configuration after `web` starts doesn't change that process's environment. Keep the two runs separate: the supplied project runs classes serially, and `await using` tears down the override's AppHost when the fact ends.

## Try it

Assert `<h1>Harbor Market</h1>` on the override's home page and run `aspire-academy check`. It tries a broken binding that forwards the custom name to the browser title but not the heading.
