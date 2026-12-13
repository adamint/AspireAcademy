---
title: Test the product API contract
order: 2
challenge: testing-api-contract
---

Test what an API caller gets: the price of a known product and the exact status for a missing one. Run `aspire-academy start testing-api-contract` in your Bazaar workspace.

Add the two facts to the `BazaarTests` partial class. Use `CreateHttpClient("api")` on the [fixture from the storefront test](../01-first-test/). `web` already waits for `api`, so that fixture's `web` readiness wait covers startup for the API cases too. Share the read-only catalog; if a case writes to it, isolate the data or reset it before the next case.

## Check JSON as data

Read `GET /products` with `GetFromJsonAsync<Product[]>`. Use a test-side record with `int Id`, `string Name` and `decimal Price`. Find product `1` and assert the name and `34.00m` price on that same item. Neither JSON spacing nor array order is part of this contract.

## Check the exact error status

Call `GET /products/999999`. `/products/nope` could return 404 just because it didn't match the `:int` route. The numeric ID reaches the lookup. Use `GetAsync` so you can inspect the status without turning the expected 404 into an exception:

```csharp
using var response = await api.GetAsync("/products/999999");
Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
```

## Try it

Run `aspire-academy check`. The two broken copies keep the product name but change the price, or return 503 for a missing ID. A caller shouldn't treat either response as correct.
