---
title: Add a Mailpit resource
order: 1
challenge: extending-custom-resource
---

Give the API a local SMTP inbox for order previews. The supplied `POST /dev/preview-order-email` sends only when called in Development; placing an order doesn't send mail. [Mailpit](https://mailpit.axllent.org/) captures the message instead of delivering it.

```bash
aspire-academy start extending-custom-resource
```

## Build the connection contract

Derive `MailPitResource` from `ContainerResource` so Aspire treats it as a container. Implement `IResourceWithConnectionString` so consumers can ask it for a connection string. `AddMailPit` registers the type, pins the image, and declares two endpoints. The browser uses `http`; the API needs `smtp`.

`GetEndpoint("smtp")` gives you an `EndpointReference` before Aspire allocates a port. Build a `ReferenceExpression` from `endpoint.Property(EndpointProperty.Host)` and `endpoint.Property(EndpointProperty.Port)`. Don't read the port directly during model creation or use the container's target port as the host port.

Reference `mail` from `api` so the preview handler receives `ConnectionStrings__mail`, like [the reporting database](/tracks/config/04-connection-string/) receives its connection string. Put the resource and its reference inside the same `IsRunMode` branch: the publish model needs neither.

Run `aspire-academy check`. If the inbox responds but the preview fails, which endpoint did your expression describe?
