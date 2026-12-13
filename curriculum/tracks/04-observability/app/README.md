# Bazaar

Bazaar starts with a PostgreSQL catalog and order status store, a Redis output cache, and a RabbitMQ order worker. In this track you'll follow the storefront's catalog request, add order telemetry, and give the API a local cache command.

Run `aspire-academy task` for the current challenge and `aspire run` to open the app and dashboard. Stop the app before running `aspire-academy check`.

Start the next challenge in this same directory with `aspire-academy start <next-id>`. Your storefront and telemetry changes carry forward. The tool replaces `Bazaar.Api/AcademyFixtures.cs` with the current challenge's grading routes; leave that file as supplied.
