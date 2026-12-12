---
title: Add a Mailpit resource
order: 1
challenge: extending-custom-resource
---

Bazaar can accept an order, but there's no way to preview the email a customer would see. For that, let's run [Mailpit](https://mailpit.axllent.org/). It accepts mail over SMTP and puts the messages in a browser inbox. Nothing gets delivered to a customer.

Start `extending-custom-resource` in a fresh workspace. It starts where the integrations track left off, with Postgres, Redis and RabbitMQ. It also includes a small endpoint in `Bazaar.Api/OrderEmailPreview.cs`. The endpoint is only mapped in Development, and it reads the SMTP host and port from `ConnectionStrings:mail`. You don't need to change the order handler.

## Give the container a type

`AddContainer` is enough if all you need is a process and a port. Here the API needs a connection string, just as it does for the catalog. A typed resource lets you describe how clients connect once, rather than building the address at each call site.

Create `MailPitResource` in the AppHost project. It derives from `ContainerResource` and implements `IResourceWithConnectionString`. Use `this.GetEndpoint("smtp")` to get a reference to the SMTP endpoint, then build the expression from the endpoint's properties:

```csharp
ReferenceExpression.Create(
    $"smtp://{endpoint.Property(EndpointProperty.Host)}:{endpoint.Property(EndpointProperty.Port)}")
```

That expression stands in for the address until Aspire knows which ports it assigned. If you put `localhost:1025` in the API, you're assuming that the port inside the container is also the port on your machine. They aren't necessarily the same.

## Wrap the setup in AddMailPit

Put `AddResource` and the image and endpoint configuration in an `AddMailPit` extension on `IDistributedApplicationBuilder`. Use one endpoint for the mail client (SMTP, target port `1025`) and another for the browser (HTTP, target port `8025`). Keep the image tag there too, so it's clear what version everyone is running.

At the call site, keep the resource and API reference inside the same `IsRunMode` branch. Mailpit is a local tool, not part of Bazaar's deployment. The reference is what delivers the connection string to the API as `ConnectionStrings__mail`; a wait alone won't do that. See [Build custom Aspire resources](https://aspire.dev/extensibility/custom-resources/) for how the resource interfaces fit together.

## Try it

Run `aspire run` and copy the API's HTTP URL from the dashboard. Replace `<api-url>` with that URL:

```bash
curl -i -X POST '<api-url>/dev/preview-order-email'
```

Look for `202 Accepted`. Open the HTTP link on the `mail` row and look for `Bazaar order preview`. If the API returns `503`, check its environment in the dashboard for `ConnectionStrings__mail`. The web inbox can open just fine even if you forgot to pass the SMTP address to the API.

```bash
aspire-academy check
```
