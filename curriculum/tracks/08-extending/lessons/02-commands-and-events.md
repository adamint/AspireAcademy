---
title: Clear the inbox from the dashboard
order: 2
challenge: extending-commands-and-events
---

After a few runs, Mailpit can have ten copies of `Bazaar order preview`. Which one came from the request you just sent? Give the `mail` row a **Clear inbox** action so you can start each try with an empty inbox.

## Put the action on mail

Mailpit already knows how to clear its own inbox: `DELETE /api/v1/messages`. You don't need an admin route in Bazaar or a script that looks up a port. In `AddMailPit`, use `WithHttpCommand` to attach an action to the resource and point it at the HTTP endpoint you named `http`.

`WithHttpCommand` defaults to `POST`, which isn't what this route expects. Set the method and ask before removing anything:

```csharp
new HttpCommandOptions
{
    Method = HttpMethod.Delete,
    ConfirmationMessage = "Delete all messages in this local preview inbox?"
}
```

Use `clear-inbox` for the stable command name and `Clear inbox` for the text you see in the dashboard. Keep the operation on the local Mailpit instance. The command deletes the messages in that inbox; it doesn't touch orders or the queue. Also set `MP_MAX_MESSAGES` to `50` on the container so repeated preview runs don't fill the inbox indefinitely.

## Log the address when it exists

A command waits for someone to click it. An event handler runs when Aspire reaches a specific point in the resource's lifecycle. For `mail`, use `OnResourceEndpointsAllocated` to log which HTTP URL was assigned. That gives you the URL next to the container logs without hardcoding the port or trying to read it during AppHost setup.

In the event callback, use `evt.Services.GetRequiredService<ResourceLoggerService>().GetLogger(resource)`. That logger writes to the resource's console log. `resource.GetEndpoint("http").Url` gives you the allocated address. Return `Task.CompletedTask` after logging it.

An allocated endpoint has an address, not a guarantee that the server is listening yet. That's enough for a log message. If you wanted to make a request from a lifecycle callback, wait until the resource is ready instead. See [AppHost eventing](https://aspire.dev/app-host/eventing/) and [Custom HTTP commands](https://aspire.dev/fundamentals/http-commands/) for the available hooks and command options.

## Try it

Run `aspire run`. On the `mail` row, open the console logs and find the HTTP URL in the allocation message. POST to the API's `/dev/preview-order-email` endpoint and open the Mailpit inbox. Then run **Clear inbox** from the `mail` row and confirm. Refresh the inbox: the preview should be gone.

```bash
aspire-academy check
```
