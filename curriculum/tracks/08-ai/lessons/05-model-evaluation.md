---
title: Test the contract, not the prose
order: 5
xp: 20
challenge: ai-model-evaluation
---

Test what fails when the model gets no retrieved context. A correct citation in the HTTP response isn't proof: the API could construct it from Qdrant and still send a bare question to chat. The fake records the catalog data from the user message at `attempts[0].context`. Assert that the response ID and the record the fake saw agree.

Use the supplied AppHost fixture rather than testing against a paid model or stubbing `IChatClient` in the API process. You want the real connection, adapter serialization, retry timing and Qdrant search. Drive `/faults` before the API request; a green happy-path test won't tell you that the no-retry mutant is broken. Use distinct queries so tests don't accidentally hit an answer cached by a previous test.

<div class="predict">

**Predict:** The fake rate-limits the first call, the API returns 200, and your test passes. Could retry still be broken?

<details><summary>Check your answer</summary>

Yes. The request might have hit a cache, or the API might have retried before `Retry-After`. Check both the number of attempts and the spacing recorded by the fake.

</details>
</div>

For the overload test, wait until the fixture has seen both model calls before submitting the third. Starting tasks together doesn't prove they were in flight at the same time. Assert the third got 429 and a retry hint, not just that one of three calls failed.

The grader replaces parts of the app to drop context, ignore quota, and admit too much work. A test must catch each changed behavior without failing startup. That's different from evaluating relevance, hallucinations, or answer quality: use real-model evaluation over a versioned dataset separately, with its own acceptance criteria and cost budget.

Run `dotnet test Bazaar.ModelTests` before `dotnet .academy/academy.cs check`. If both pass, try removing one assertion and see which mutant gets through.
