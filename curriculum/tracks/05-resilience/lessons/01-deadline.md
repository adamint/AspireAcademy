---
title: Give the catalog a deadline
order: 1
xp: 25
challenge: resilience-deadline
---

Start the lab above. Point `GET /catalog/live` at a supplier that takes three seconds and keep Bazaar's reply under 1.8 seconds. Edit `Bazaar.Api/SupplierDeadline.cs`; the local product must still come back with its price, but don't turn unknown stock into “sold out.”

### Bound what the caller waits for

The database and supplier answer different questions. A supplier timeout doesn't invalidate the product record; pretending it returned zero stock is a separate correctness bug. Keep the 200 and mark stock unavailable explicitly. The checkout path might make a different choice if it can't safely confirm availability.

[ServiceDefaults](https://aspire.dev/get-started/csharp-service-defaults/) configures factory-created clients, not just the clients that ask for resilience. Bazaar uses [Microsoft.Extensions.Http.Resilience 10.10.0](https://github.com/dotnet/extensions/blob/02107c65bab30aad9e35b5133ed643eaa77bccd8/src/Libraries/Microsoft.Extensions.Http.Resilience/Resilience/HttpStandardResilienceOptions.cs). Its standard pipeline is rate limiter → total timeout → retry → breaker → attempt timeout. The outer timeout is **30 seconds** across sends and retry delays inside the pipeline; the attempt timeout is **10 seconds** for each send. A five-second caller doesn't get a five-second service because those defaults exist.

Override the policy for the supplier client only. Adding another handler needn't remove the first one; nested retries can multiply the number of attempts. `RemoveAllResilienceHandlers()` removes earlier resilience registrations for that client without removing discovery. The pinned package marks this API experimental (`EXTEXP0001`); the lab project opts in. These handler deadlines cover the HTTP pipeline, not arbitrary work before it or a response body streamed afterward. Give streamed reads their own cancellation budget.

<div class="predict">

**Predict:** Can the standard client wait 10 seconds for each of four attempts when the supplier never sends headers?

<details><summary>Check your answer</summary>

No. The outer 30-second budget includes attempt time and retry delays. It can cancel the request during a delay or an in-flight attempt before all four attempts run.

</details>
</div>

Run `dotnet .academy/academy.cs check`. Compare the degraded request with the healthy one. Both return the product, but only one has a known stock value.
