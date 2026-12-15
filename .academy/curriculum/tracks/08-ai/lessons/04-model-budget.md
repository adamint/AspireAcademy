---
title: Budget model requests
order: 4
xp: 20
challenge: ai-model-budget
---

Induce one 429 on a cold request. Retry at the chat boundary so you don't pay for retrieval and embeddings again. Treat `Retry-After` as a floor; positive jitter spreads callers after that floor. If the delay doesn't fit, stop. A second retry layer in the SDK turns one application attempt into several upstream calls. See [Retry safely](/tracks/resilience/02-retry-safely/) for choosing backoff when the server gives no hint; here Bazaar gives up without one.

Start one deadline before embedding the question; share it with retrieval, chat and the retry delay. A late provider may still finish and bill even after your caller gives up. A 504 is the caller's deadline; a 503 here is a failed dependency. Neither gets cached. A cancelled client no longer needs either response. The catalog endpoints still work when only chat is failing.

<div class="predict">

**Predict:** The provider says `Retry-After: 2`, but the caller has 400 ms left. Is retrying now better than returning a failure?

<details><summary>Check your answer</summary>

No. Calling before two seconds ignores the quota hint. Waiting two seconds breaks the caller's deadline; fail without another call.

</details>
</div>

Cache a successful public catalog answer for a short absolute lifetime. It's a stale copy by design: a later request can return text about a product that's since changed. For a live catalog, key or invalidate on the index version; for private data, also include tenant and authorization scope. Don't reuse a response across models, prompt policies, or users just because their text matched.

Give cold requests two permits and reject excess work instead of queueing it behind quota delays. This is a per-process limit, not a provider-wide quota or concurrent cache-miss coalescing. With three replicas the provider can still see six calls in flight.

Two requests can spend very different numbers of tokens. In a real assistant, bound the retrieved context and output tokens separately from concurrency. Don't retry a streamed completion after exposing chunks to the caller; a replacement stream can duplicate or contradict what the caller already saw.

Run `dotnet .academy/academy.cs check` and compare the fixture's counters for one retried request and one repeated prompt.
