# Bazaar

Bazaar after the first two tracks: an Aspire app with an API backed by Postgres, a Redis output cache, a RabbitMQ queue with an order worker, and a web front end.

```bash
aspire run
```

Run `aspire-academy task` to see what this track asks you to do next.

`Bazaar.Tests` is the test project for this track. Once you've written your first test, start Docker and run `dotnet test Bazaar.Tests` from this folder. The tests start their own copy of Bazaar, so stop any manual Bazaar run first.
