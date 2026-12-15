---
title: Connect to an existing reporting database
order: 4
xp: 20
challenge: config-connection-string
---

An optional dependency has two failure cases: it isn't configured, or it was configured but can't serve the request. Let Bazaar start in the first case. In the second, fail the reporting request at the point of use; don't put reporting in the catalog's startup or readiness path.

The [parameter and the connection reference](https://aspire.dev/fundamentals/external-parameters/) control different things: whether the input must have a value and whether injection may proceed without one. A missing optional input can be omitted from the environment, but an explicitly supplied empty value is still empty. Handle both. Aspire 17.0.1's `publish-manifest` step doesn't support optional parameter inputs; this lab grades run mode.

<div class="predict">

**Predict:** `catalogdb` is healthy and reporting's input is valid, but the reporting server refuses connections after startup. Would making the input required prevent that failure?

<details><summary>Check your answer</summary>

No. A required parameter proves a value exists, not that any service can use it. Fail the query without returning credentials or exception details, and leave the catalog on its own connection.

</details>
</div>

Run `dotnet .academy/academy.cs check`. It starts Bazaar with both optional inputs blank, then changes reporting to an unreachable address and to two working databases in the disposable PostgreSQL instance.
