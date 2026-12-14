---
title: Show when the preview inbox is ready
order: 3
challenge: extending-health-and-urls
xp: 125
---

Keep **Clear inbox** disabled until Mailpit can use its message store. Then stop Mailpit with the API still running. Preview requests should fail cleanly and recover when the inbox comes back; catalog requests should keep working throughout.

## Probe one path, link to another

Mailpit's [`/readyz`](https://mailpit.axllent.org/docs/integration/healthchecks/) checks startup and storage. `/livez` answers whether the HTTP server is up. Probe the endpoint whose success means the operation you're gating can proceed. The HTTP probe is for inbox operations; the API's SMTP greeting probe answers a different question.

`WithUrlForEndpoint` changes the dashboard link for an existing endpoint. Giving the link a label doesn't change what Aspire probes. Keep the link pointed at the inbox, not the probe response.

## Use the probe result

Adding a health check doesn't change the default HTTP command policy, which allows both Running and RuntimeUnhealthy. `UpdateState` takes a current snapshot. Treat a missing health result as unknown, not healthy.

Startup order doesn't protect an API from a dependency that stops later. Keep the optional dependency out of the catalog's startup wait and readiness policy. The client must still handle a failed send: the inbox could stop between a successful probe and the request.

<div class="predict">

**Predict:** Mailpit passed its first probe and `ResourceReadyEvent` fired. Mailpit stops. What should happen to the command and to a catalog request?

<details><summary>Check your answer</summary>

The command should be disabled on the next snapshot; the earlier ready event doesn't say anything about current health. The catalog should still answer because mail is only required by the preview feature.

</details>
</div>
