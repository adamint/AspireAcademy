---
title: Meet Bazaar
order: 1
---

Every track in Aspire Academy works on the same app, Bazaar. It's a small store with two .NET services:

- `Bazaar.Api` serves the product catalog at `/products`.
- `Bazaar.Web` renders the store page and calls the API for products.

It's deliberately the kind of app most of us already have. It works, but running it is a chore. You open two terminals, start the API first, then start the web app, and the web app finds the API through a URL hardcoded in `appsettings.json`:

```json
{
  "ApiBaseUrl": "http://localhost:5100"
}
```

That URL is the problem in miniature. Change the API's port, run it in a container, or deploy it, and the web app breaks. Add a database and a cache and you have five things to start in the right order, each with its own connection string to keep in sync.

Aspire fixes that by describing the whole app in code, in an **AppHost**. The AppHost knows every service, what each one depends on, and how they connect. `aspire run` starts all of it, wires up the connections and opens a dashboard with logs, traces and health for everything.

This track adds Aspire to Bazaar without rewriting it:

1. Add an AppHost that runs both services.
2. Add ServiceDefaults for telemetry and health checks.
3. Replace the hardcoded URL with service discovery.
4. Move configuration into AppHost parameters.

Later tracks add a real database, a cache, tests and a deployment to the same app.

## Set up

You need the .NET 10 SDK and the Aspire CLI:

```bash
curl -sSL https://aspire.dev/install.sh | bash   # macOS and Linux
irm https://aspire.dev/install.ps1 | iex         # Windows
aspire --version
```

Then install the Aspire Academy tool, which hands out challenges and grades them on your machine:

```bash
dotnet tool install -g AspireAcademy.Tool
```

## Try it

```bash
aspire-academy start basics-add-apphost
cd bazaar
dotnet run --project Bazaar.Api
```

In a second terminal, run `dotnet run --project Bazaar.Web` and open http://localhost:5200. That's the "before" picture. Keep it in mind, because after the next lesson you won't need the second terminal again.
