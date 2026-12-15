---
title: Reference the shipping partner
order: 2
xp: 20
challenge: config-external-service
---

A partner can move the quote endpoint from `/v1/` to `/v2/` without changing the quote operation. Put the versioned base URL in AppHost configuration and keep only the relative operation path in the client. A reference supplies an address; it doesn't schedule or supervise the remote process. See [the external service API](https://aspire.dev/reference/api/csharp/aspire.hosting/externalservicebuilderextensions/methods/#addexternalservice).

<div class="predict">

**Predict:** Discovery resolves `shipping` to `https://partner.example/v1/`. What path does the partner receive if your client also requests `/v1/quote.json`?

<details><summary>Check your answer</summary>

`/v1/v1/quote.json`. The Aspire resolver prepends the discovered path, which isn't the same as resolving a root-relative path against a plain `HttpClient.BaseAddress`.

</details>
</div>

A 200 from the partner doesn't prove the quote is usable. Treat an absent amount differently from zero and keep caller cancellation distinct from an upstream failure. The [Resilience track](/tracks/resilience/) covers how retries spend a caller's deadline.

Run `dotnet .academy/academy.cs check`. The supplied transport sees the request after discovery and returns valid, empty, and slow responses without an account or a second process.
