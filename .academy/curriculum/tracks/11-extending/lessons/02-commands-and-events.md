---
title: Clear the inbox from the dashboard
order: 2
challenge: extending-commands-and-events
xp: 125
---

Give operators a **Clear inbox** action and a resource log that shows where the inbox opens. The allocation handler should never clear the inbox.

## Choose the event by what it guarantees

[`BeforeStartEvent`](https://aspire.dev/app-host/eventing/) is AppHost-wide. Its model and services are available, but this isn't the point to read a resource's assigned address. `BeforeResourceStartedEvent` applies to one resource and runs before Aspire starts it.

Use `OnResourceEndpointsAllocated` when you need the assigned address, such as for a resource log. `ResourceEndpointsAllocatedEvent` doesn't tell you whether the process is listening. `ResourceReadyEvent` signals the first ready transition; it isn't a feed of health changes.

## Make the operator action explicit

[`WithCommand`](https://aspire.dev/fundamentals/custom-resource-commands/) registers an AppHost callback that returns `Task<ExecuteCommandResult>`. Use it for work that needs more than one HTTP request or doesn't use HTTP. For a single request, `WithHttpCommand` resolves a named endpoint at invocation time and reports an unsuccessful response as a failed command.

`HttpCommandOptions` inherits `CommandOptions`. Set a confirmation prompt for destructive work in the dashboard and check the service's API for the method. `WithHttpCommand` defaults to `POST`.

<div class="predict">

**Predict:** The dashboard shows **Clear inbox** and the resource log shows the right URL. Can that still be broken?

<details><summary>Check your answer</summary>

Yes. The name proves the command is registered and the log proves Aspire allocated an address. Seed the inbox, invoke the command, and check that the message is gone. That tests the request against the actual recipient.

</details>
</div>
