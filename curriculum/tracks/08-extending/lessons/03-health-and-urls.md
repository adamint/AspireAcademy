---
title: Show when the preview inbox is ready
order: 3
challenge: extending-health-and-urls
---

The AppHost logs Mailpit's URL before Mailpit necessarily answers requests. If you click **Clear inbox** right after a restart, you want Aspire to know when the inbox is actually ready. Give it a health check for that.

## Ask Mailpit if it's ready

Mailpit serves [`/readyz`](https://mailpit.axllent.org/docs/integration/healthcheck/) on its HTTP endpoint. It also has `/livez`. A liveness endpoint tells you whether the process is alive; readiness tells you whether it's ready to serve traffic. Use `/readyz` here because you care about when the inbox can handle a request.

Add the check on the Mailpit resource, not in Bazaar's API:

```csharp
resource.WithHttpHealthCheck("/readyz", endpointName: "http");
```

Naming the HTTP endpoint matters because `mail` also has an SMTP endpoint. The AppHost runs the check through the assigned HTTP address. You don't have to add an endpoint to Bazaar just to report Mailpit's status.

A health check is useful even if nothing waits for the resource. Don't make the whole API wait for Mailpit here: the mail preview is optional, and you should still be able to browse the catalog if the inbox is down. If a service couldn't do its job without Mailpit, `WaitFor(mail)` would be a separate choice. See [Health checks](https://aspire.dev/fundamentals/health-checks/) for how they affect startup.

## Name the link you actually use

The health check should hit `/readyz`; people should land on the inbox. Use `WithUrlForEndpoint` on the existing `http` endpoint and set `DisplayText` to `Preview inbox`. Leave the URL itself alone so it still opens the root. If Aspire changes the address on the next run, the dashboard link follows it.

This only changes how the link appears in the dashboard. It doesn't expose the endpoint to the public or change where SMTP traffic goes. The [custom URL guide](https://aspire.dev/fundamentals/custom-resource-urls/) also shows how to add a second link when you need a different path.

## Try it

Run `aspire run` and watch the health column on the `mail` row. Once it's healthy, click **Preview inbox** and make sure it opens Mailpit, not the readiness response. Try `<inbox-url>/readyz` in another tab to see what Aspire checks. Send a preview email to make sure the separate SMTP path still works.

```bash
aspire-academy check
```
