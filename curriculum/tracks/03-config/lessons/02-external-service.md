---
title: Reference the shipping partner
order: 2
challenge: config-external-service
---

Bazaar can accept an order, but it can't tell you what it costs to ship it. The shipping team already runs an API for quotes. Bazaar needs its address, not another container. Give the partner a name in the AppHost and let the API resolve it the same way the store resolves `api`.

## Model the service without starting it

Use `AddExternalService` for an HTTP dependency managed somewhere else. For example, a returns partner could look like this:

```csharp
var returns = builder.AddExternalService("returns", "https://returns.example/");
```

For Bazaar, use `shipping` and read `Shipping:Url` from the AppHost's configuration, with a placeholder URL as the fallback. Add a reference on `api`, the only caller. The reference sends `services__shipping__https__0` to the API for an HTTPS URL, or `services__shipping__http__0` for an HTTP URL. The AppHost doesn't start the service. Don't add a `WaitFor` or make the whole store wait on a quote at startup.

## Ask for the quote by name

`Bazaar.Api` already calls `AddServiceDefaults()`. That configures service discovery for clients from `IHttpClientFactory`. Register a named client with a logical address, as in this returns example:

```csharp
builder.Services.AddHttpClient("returns", client =>
    client.BaseAddress = new Uri("https+http://returns/"));
```

Use the corresponding `shipping` client in the API's new `/shipping/quote` route. Have it request `quote.json`, which returns a JSON object with `amount` and `currency`. Prefer HTTPS, but leave HTTP as a fallback for the loopback test below. A real partner shouldn't get requests over plain HTTP. Return a gateway error if the partner sends an error or an invalid response instead of returning a made-up quote.

The code that asks for a quote doesn't know the partner's address. Change it in the AppHost's configuration and restart; you don't need to edit the client. See [service discovery](https://aspire.dev/fundamentals/service-discovery/) and the [external service API](https://aspire.dev/reference/api/csharp/aspire.hosting/externalservicebuilderextensions/methods/#addexternalservice).

## Try it

The `.example` address isn't a live partner. From the Bazaar workspace, make a local fixture and serve it with Python 3:

```bash
mkdir -p shipping-demo
printf '%s\n' '{"amount":4.25,"currency":"USD"}' > shipping-demo/quote.json
python3 -m http.server 5320 --bind 127.0.0.1 --directory shipping-demo
```

In another terminal, run `Shipping__Url=http://127.0.0.1:5320/ aspire run`. Once the API is healthy, try `curl http://localhost:5310/shipping/quote`. You should see the quote from the file. The dashboard shows `shipping` even though Aspire didn't start that server. Stop both processes, remove the demo fixture, then run `aspire-academy check`. The grader checks the model and injected configuration without calling the partner.
