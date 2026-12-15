---
title: Open the circuit, then recover
order: 3
xp: 25
challenge: resilience-circuit-breaker
---

Supplier returns 503 for everything, but Bazaar keeps calling it. Change `supplier-breaker` so that, once it opens, the next caller still gets 503 but the supplier sees no request. A quick response alone isn't evidence that the breaker opened.

### Open is a temporary decision

A deadline bounds one caller's wait. A breaker remembers recent attempts across callers and rejects further work before it reaches the failing dependency. Once the break duration expires, the first admitted call acts as a half-open probe: success closes the circuit; a handled failure reopens it. Restarting the process is not a recovery strategy.

The standard pipeline puts the breaker **inside** retry, so its sample is of outbound attempts, not incoming requests. The pinned HTTP breaker inherits Polly's defaults: **10%** handled failures, at least **100** attempts in a **30-second** sampling window, and a **5-second** break ([Polly 8.7 constants](https://github.com/App-vNext/Polly/blob/8.7.0/src/Polly.Core/CircuitBreaker/CircuitBreakerConstants.cs)). Copying those thresholds to a low-traffic client can keep a totally broken circuit closed. The lab uses a two-attempt threshold to make the experiment quick, not as production guidance.

The [standard options validator](https://github.com/dotnet/extensions/blob/02107c65bab30aad9e35b5133ed643eaa77bccd8/src/Libraries/Microsoft.Extensions.Http.Resilience/Resilience/Internal/Validators/HttpStandardResilienceOptionsCustomValidator.cs) requires the sampling window to be at least twice the attempt timeout. Shrinking the window to five seconds without changing the ten-second attempt timeout fails before you send a request.

<div class="predict">

**Predict:** Eight calls per minute all fail for an hour. Will the standard breaker necessarily open?

<details><summary>Check your answer</summary>

No. The failure ratio is 100%, but no 30-second sampling window will reach 100 attempts at that traffic rate without a substantial burst. Alert on failures even when the breaker never opens.

</details>
</div>

Run `dotnet .academy/academy.cs check`. Set the supplier to `none` without resetting stats and watch successful calls resume without replacing either process.
