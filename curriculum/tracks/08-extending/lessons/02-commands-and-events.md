---
title: Clear the inbox from the dashboard
order: 2
challenge: extending-commands-and-events
---

Log Mailpit's URL when Aspire allocates it. Clear the inbox only when an operator asks. Both changes belong in `AddMailPit`.

```bash
aspire-academy start extending-commands-and-events
```

## An address isn't readiness

`OnResourceEndpointsAllocated` receives `ResourceEndpointsAllocatedEvent` after Aspire assigns addresses. Resolve `ResourceLoggerService` from `evt.Services` and log `resource.GetEndpoint("http").Url` on the `mail` row. Don't contact the service from this callback: having an address doesn't mean the server is listening. `BeforeResourceStartedEvent` is a pre-start hook, not a readiness signal either.

Mailpit already exposes `DELETE /api/v1/messages`. Use `WithHttpCommand` rather than adding an admin route to Bazaar. Unlike the [catalog command](/tracks/observability/03-dashboard-commands/), this action needs `HttpCommandOptions.Method = HttpMethod.Delete`, not the default `POST`. Set `ConfirmationMessage` before exposing the action.

If the action didn't fit one HTTP request, `WithCommand(name, displayName, executeCommand, commandOptions)` takes an AppHost callback returning `Task<ExecuteCommandResult>`. `WithHttpCommand` builds that callback for you and uses `HttpCommandOptions`, which inherits `CommandOptions`.

Run `aspire-academy check`. Try leaving out the method: does the command name still pass? Which check catches the mistake?
