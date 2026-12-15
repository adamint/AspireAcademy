# Bazaar

Bazaar starts with a PostgreSQL catalog and order status store, a Redis output cache, and a RabbitMQ order worker. You'll trace an order across RabbitMQ, then use a supplied dashboard action to refresh a stale catalog.

Run `dotnet ../.academy/academy.cs task` for the current challenge and `aspire run` to open the app and dashboard. Stop the app before running `dotnet ../.academy/academy.cs check`.

Start `observability-custom-telemetry` first, then run `dotnet ../.academy/academy.cs start observability-dashboard-commands` from that same directory. Your telemetry changes carry forward. The grader replaces `Bazaar.Api/AcademyFixtures.cs` with the next challenge's grading routes; leave that file as supplied.
