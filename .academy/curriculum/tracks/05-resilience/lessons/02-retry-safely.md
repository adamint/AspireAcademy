---
title: Retry the read, not the write
order: 2
xp: 25
challenge: resilience-retry-safely
---

`GET /supplier/stock` has two flashes of 500 and then answers. Make one call to Bazaar survive both. `POST /supplier/reservations` also gets a 500, but there might already be a reservation. Make the supplier logs show one write, not three.

### Retries spend someone else's capacity

The standard handler in [10.10.0](https://github.com/dotnet/extensions/blob/02107c65bab30aad9e35b5133ed643eaa77bccd8/src/Libraries/Microsoft.Extensions.Http.Resilience/Polly/HttpRetryStrategyOptions.cs) considers 408, 429, 5xx, network errors and attempt timeouts transient. It starts with **three retries** after the original send, exponential backoff with a **2-second base delay**, and jitter enabled. That base is a target, not a schedule; jitter may make any particular gap shorter than the previous one. A valid `Retry-After` header can supply the delay instead. All of it still has to fit in the total budget. See the [Polly defaults](https://github.com/App-vNext/Polly/blob/8.7.0/src/Polly.Core/Retry/RetryConstants.cs).

If two tiers both retry twice, a single caller can cause nine sends at the bottom. Pick a layer to own retries for the operation. Exponential backoff spreads a caller's attempts over time; jitter keeps callers whose first attempt failed at the same instant from retrying together. The grader checks for longer gaps within a read and different gaps across reads that see the same faults. It ignores the fastest and slowest samples so one scheduling spike doesn't make fixed delays look jittered.

The default handler can retry POST. Disable retries for unsafe methods when the operation lacks an idempotency contract, even if the status qualifies as transient. Hedging sends a second request before the first fails; it can reduce tail latency for cheap safe reads but increases work precisely when the dependency is slow.

<div class="predict">

**Predict:** Supplier commits a reservation and then its response fails. If the retry succeeds, what did Bazaar actually reserve?

<details><summary>Check your answer</summary>

Possibly two reservations. The second response only describes the second attempt; it cannot tell you whether the first write committed.

</details>
</div>

Run `dotnet .academy/academy.cs check`. To inspect your own timings, inject `flaky` with `failFirst: 2`, call Bazaar once, and compare the supplier's first three `timestampsMs` values at `/faults/stats`.
