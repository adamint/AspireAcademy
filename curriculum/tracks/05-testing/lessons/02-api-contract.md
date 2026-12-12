---
title: Test the product API contract
order: 2
challenge: testing-api-contract
---

The storefront test tells you that a product made it into the page. It doesn't tell you what the API does when a product is missing. Check that directly: a client should be able to tell the difference between an existing product and a missing one without guessing from the response body.

## Call the API by resource name

Reuse the class fixture from the storefront test. Add the API cases to the same test class so xUnit shares one AppHost across all three facts. This is a good fit for read-only requests. If you later add cases that edit the catalog, give those cases their own data or reset it between tests. A test shouldn't depend on which fact ran before it.

Wait for `api` to be healthy and ask the application for `CreateHttpClient("api")`. This time there's no storefront in the request path. If the API cases pass but the storefront fails, you can narrow your investigation to what happens above the API. If both fail, check the API startup and its dependencies first.

## Check JSON as data

The API's `GET /products` response is a JSON array. Decode it into a small record in the test project with the fields you care about. `GetFromJsonAsync<Product[]>` also fails if the server doesn't send a successful response. Assert that the list includes the known ID and name. Avoid testing the exact array order, spacing in the JSON, or every seeded row unless a caller actually depends on those things.

## Check the exact error status

`GET /products/{id}` returns `404 Not Found` if the catalog doesn't have that ID. A successful response with an empty body isn't the same thing. It forces callers to handle two meanings of success. For a missing product, use `GetAsync` so you can inspect `response.StatusCode` directly:

```csharp
using var response = await api.GetAsync(path, cancellationToken);
Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
```

Use a numeric ID that isn't in the seed. A request to `/products/nope` could return 404 because it never matched the `:int` route, even if the API handles missing records incorrectly.

See [Access resources in tests](https://aspire.dev/testing/accessing-resources/) for how the test client finds endpoints.

## Try it

Run `aspire run`, find `api` in the dashboard, and request `/products` and `/products/999999`. Check the list for ID `1` and the second response for 404. Stop that run, then run `dotnet test Bazaar.Tests`. There should be three passing facts, including the storefront test. Run `aspire-academy check`.
