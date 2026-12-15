---
title: ServiceDefaults and health checks
order: 2
xp: 20
challenge: basics-service-defaults
---

Make the AppHost probe `/health` on both services. On `api`, the grader can make the catalog check fail for one request while the process keeps running.

Read the [ServiceDefaults template](https://aspire.dev/get-started/csharp-service-defaults/), especially `Extensions.cs`. It belongs to your solution: it registers health checks, instruments logs, metrics, and traces, and enables OTLP export if an endpoint is configured. It also adds discovery and a [resilience pipeline](/tracks/resilience/01-deadline/) to factory-created HTTP clients, not clients made with `new HttpClient()`.

**Running, alive, and ready aren't synonyms.** Running is a process state. Readiness tells a caller or orchestrator whether to send work; liveness tells a supervisor whether a restart might help. A temporary catalog outage can justify withholding traffic without restarting a healthy process.

The template's `/health` includes all registered checks; `/alive` includes only checks tagged `live`. Its `self` check doesn't test the catalog. Both routes are Development-only. An AppHost probe calls an existing route; registering the probe doesn't create that route or configure production traffic handling.

<div class="predict">

**Predict:** What does each route return with `?simulate-not-ready=1`? What does a `404` from `/health` mean if the unmodified template is running in Production?

<details><summary>Check your answer</summary>

In Development, `/health` returns `503` because the catalog check runs and fails. `/alive` returns `200` because the check isn't tagged `live`. In Production, `404` means the template didn't map the route, not that it ran a readiness check and failed.

</details>
</div>

Run `dotnet .academy/academy.cs check`. If both routes look right but the probe check fails, look at the probe's path in `Bazaar.AppHost/AppHost.cs`, not the endpoint mapping in `Bazaar.Api`.
