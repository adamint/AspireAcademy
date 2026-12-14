---
title: Build a Mailpit integration
order: 1
challenge: extending-custom-resource
xp: 150
---

Give Bazaar a local inbox for order previews. Build the AppHost extension that runs [Mailpit](https://mailpit.axllent.org/) and the API extension that configures its SMTP client. The supplied preview route is Development-only. Placing an order doesn't send mail.

## Agree on a connection contract

A [hosting integration](https://aspire.dev/integrations/custom-integrations/hosting-integrations/) models a dependency. A `ContainerResource` tells Aspire how to run it; an `IResourceWithConnectionString` tells Aspire what to give a consumer. Keep that contract on the resource type. Callers shouldn't have to know which endpoint or URI scheme the client uses.

A `ReferenceExpression` describes a value before Aspire can resolve it. For example, a cache integration can compose its address from an endpoint's host and port properties without reading the assigned port at model build time. Aspire resolves those properties for the consumer when it evaluates the reference. The container's target port is not a substitute for that address.

The [connection string lesson](/tracks/config/04-connection-string/) covers how the value reaches configuration. Keep the local inbox and its reference out of the [publish model](/tracks/deploy/01-compose/).

## Register what the API needs

A [client integration](https://aspire.dev/integrations/custom-integrations/client-integrations/) turns configuration into a usable client and wires up its health check and telemetry. SMTP transport is supplied; your extension owns the registrations. Reuse the client for the preview route and its named health check. That check reads an SMTP greeting without sending a message. Keep it separate from the catalog's `/health`: preview mail is optional.

The client uses its own `ActivitySource`. Subscribe to that source on the API's existing tracer provider. A send can work without that subscription, but the dashboard won't show the SMTP span.

<div class="predict">

**Predict:** The inbox opens and the API receives an SMTP URI pointing at the inbox's HTTP port. Would you expect the client probe to pass?

<details><summary>Check your answer</summary>

No. The HTTP listener won't send the SMTP greeting the client expects. The browser link proves that one listener works, not that the API can use the other one.

</details>
</div>
