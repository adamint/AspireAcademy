---
title: Add the Python recommendations service
order: 2
challenge: polyglot-python-service
---

Give Bazaar a recommendations endpoint without putting the recommendation logic in the catalog API. The starter includes a FastAPI service in `recommendations/`. It returns two product IDs for now. The point is to get the boundary working before you pick a ranking algorithm.

## Run the ASGI app

Install [`Aspire.Hosting.Python`](https://aspire.dev/integrations/frameworks/python/) in the AppHost at version `17.0.1`. For this project, use `AddUvicornApp`. The entry point `main:app` means “import `main.py` and serve its `app` object.” That's different from `AddPythonApp`, which runs a Python script.

The included `pyproject.toml` declares FastAPI and Uvicorn. You'll need uv and Python 3.11 through 3.14. Choose uv in the AppHost so Aspire can install the dependencies into the project's environment and run Uvicorn there. You don't have to activate a virtual environment before running Aspire.

Unlike the Vite resource, this service needs you to declare its HTTP endpoint. Uvicorn reads `UVICORN_PORT`:

```csharp
.WithHttpEndpoint(env: "UVICORN_PORT")
```

That gives the process and Aspire's proxy the same port assignment without hardcoding one in `main.py`. The catalog API is the caller, so leave the Python endpoint internal. You can add a health check at `/health` so the API waits until the service can answer HTTP, not just until its process starts.

## Call it from the catalog API

Put the resource reference on the API. `Bazaar.Api` already uses service discovery through `AddServiceDefaults()`. Register a client with the logical address instead of copying the address from the dashboard:

```csharp
builder.Services.AddHttpClient("recommendations", client =>
    client.BaseAddress = new Uri("https+http://recommendations"));
```

Aspire can configure Uvicorn to use HTTPS when a development certificate is available. `https+http` tells service discovery to use that endpoint if present and fall back to HTTP otherwise. It's not a URL to paste into your browser.

Add an API route that uses `IHttpClientFactory` to call the Python service at `/recommendations` and returns the JSON. Matching paths on the two resources is fine; the client's base address determines which service gets the request. Let the catalog routes keep working if a recommendation request fails. There's no reason for `/products` to call Python.

## Try it

Run `aspire run`. In the dashboard, check that `recommendations` is running. Open the API's HTTP endpoint and append `/recommendations`. You should see `{"productIds":[2,4]}`. Check `/products` too. IDs 2 and 4 should still resolve in the same catalog you used in the storefront.

Run `aspire-academy check`. It checks that the API references the Python resource and that the resource declares an HTTP endpoint. It doesn't install packages or call the route, which is why the dashboard check matters here.
