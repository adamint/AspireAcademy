---
title: Follow the failing request
order: 2
xp: 25
---

Start with two plausible causes, not a file to edit. For a slow lookup, compare elapsed time at the client to the supplier's first and last attempt. One long supplier span and several short failed spans call for different changes. Keep the fault active for the confirming request; otherwise recovery can look like a fix.

Open the failing request in **Traces**. `aspire otel traces api --limit 5` finds recent candidates; `aspire otel traces --trace-id <id>` shows the span tree. For orders, compare the ID in the API response with the worker's structured log. If dispatch happened but its span shows up only in a *different* trace, investigate the hop that lost the context before changing the exporter. If there is no dispatch evidence, investigate the worker and queue first. See [the dashboard incident](/tracks/operate/01-find-the-bug/) and [trace propagation](/tracks/observability/01-custom-telemetry/).

If you're using [Aspire's agent tooling](/tracks/operate/03-building-with-ai/), ask for the failing resource and trace ID before asking for a patch. An agent's explanation without an observable request or resource state is another hypothesis.

<div class="predict">

**Predict:** A retry records a fresh `reservationId`, but the caller times out again. What does the second timeout tell you about the two reservations?

<details><summary>Check your answer</summary>

Nothing about whether either reservation was applied. A timeout describes the caller's observation; it is not evidence that the supplier rolled back. Check the supplier's side effects before proposing another attempt.

</details>
</div>

If a resource never starts, compare `aspire describe` to its [console logs](https://aspire.dev/reference/cli/commands/aspire-logs/). If it started and later stopped serving, compare the liveness and readiness probes while the dependency is still down. Don't infer either result from a single green resource row. The owning lessons cover [health and waits](/tracks/basics/03-service-defaults/), [data and messaging](/tracks/integrations/), and [supplier resilience](/tracks/resilience/).

Rerun the same request after the fix, then restore the supplier, worker, or broker and watch for recovery. Keep the pre-fix failure and post-fix recovery evidence next to each other. [Restore the resources you stopped and stop the AppHost](/tracks/capstone/01-incident/) before running `dotnet .academy/academy.cs check`.
