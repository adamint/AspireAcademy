---
title: Pass deployment settings as parameters
order: 2
challenge: deploy-parameters-in-prod
---

The Compose file is about where Bazaar runs. It shouldn't also decide what this deployment calls its store or what password it uses for PostgreSQL. You'll keep the store name as a parameter and give the database password a name the deployment can supply.

## Declare the input in both modes

`store-name` already exists in the AppHost. `web` reads it as `Store__Name`, which maps to `Store:Name` in the storefront. The `"Bazaar"` value in AppHost configuration works for a local run. In the published file, look for `${STORE_NAME}` instead of the local value. The same Compose file should work for two stores with different names.

For sensitive inputs, use `secret: true`. Here's the shape for a service that needs an API token:

```csharp
var token = builder.AddParameter("inventory-token", secret: true);
inventory.WithEnvironment("INVENTORY_TOKEN", token);
```

For Bazaar, you're giving a password to a database server, not adding a new setting to the API. `AddPostgres` takes a parameter resource as its `password` argument. The integration uses it to configure PostgreSQL and build the connection string. `api` already references `catalogdb`, so the client still reads `ConnectionStrings__catalogdb`. Don't pass the password to the API separately or change its client registration.

Don't put the parameter declaration inside `IsRunMode`, even if the only value you have today is local. The declaration is how the publisher knows an input exists. Where the value comes from is a separate decision.

## A template isn't a secret store

The generated `.env` is a list of inputs for Compose. Open it alongside `docker-compose.yaml` and follow the password placeholder from `POSTGRES_PASSWORD` to its declaration in the template. The password should be unfilled. `secret: true` marks the value as sensitive; it doesn't encrypt an `.env` file you fill in later. Don't commit real environment files.

For a local run, use the dashboard's parameter prompt or the AppHost's user secrets under `Parameters:postgres-password`. If you already ran Bazaar with a persistent database volume, changing `POSTGRES_PASSWORD` doesn't reset the password inside the existing database. Use its current password or work in a fresh workspace; don't remove a volume just to try this.

See [external parameters](https://aspire.dev/fundamentals/external-parameters/) and [PostgreSQL hosting](https://aspire.dev/integrations/databases/postgres/postgres-host/) for the configuration keys and overloads.

## Try it

Switch to `aspire-academy start deploy-parameters-in-prod` in the Compose workspace. After wiring the password, run `aspire publish -o ./compose-preview` again. Read the storefront and database environment entries, and check that `api` still gets the catalog connection. Run `aspire-academy check`. It supplies test values when inspecting the model, so you don't need to fill in `.env` or enter a real password for the check.
