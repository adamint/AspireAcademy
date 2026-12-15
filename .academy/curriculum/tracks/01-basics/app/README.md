# Bazaar

A small store: `Bazaar.Api` serves the product catalog and `Bazaar.Web` renders it.

Right now you run it the old way, in two terminals:

```bash
dotnet run --project Bazaar.Api
dotnet run --project Bazaar.Web
```

Then open http://localhost:5200. The web app finds the API through the hardcoded `ApiBaseUrl` in `Bazaar.Web/appsettings.json`.

The Aspire Academy challenges turn this into an Aspire app, one step at a time. Run `dotnet ../.academy/academy.cs task` to see what's next.
