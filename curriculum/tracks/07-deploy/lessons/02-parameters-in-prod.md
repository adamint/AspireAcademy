---
title: Pass deployment settings as parameters
order: 2
challenge: deploy-parameters-in-prod
---

Give `postgres`, `api` and `worker` the same database password without copying it into any of their settings. If you override `POSTGRES_PASSWORD` on the server alone, the clients' connection strings still use the password PostgreSQL was configured with in the AppHost.

Pass the secret `catalog-password` parameter to `AddPostgres` as its `password` argument. The integration uses that resource for both `POSTGRES_PASSWORD` and the password in the connection strings from `catalogdb`. Don't add a password setting to either client.

## Follow the placeholder

In the generated file, `web`'s `Store__Name` uses `${STORE_NAME}`. Follow the same pattern for the database: find the placeholder on `postgres`, then find it inside both `ConnectionStrings__catalogdb` values. If you see `${POSTGRES_PASSWORD}` in a client's connection string instead of `${CATALOG_PASSWORD}`, the client is still using the generated input.

Publish leaves an unfilled `.env` template when it captures inputs. `secret: true` marks the value sensitive; it doesn't encrypt an `.env` you fill in later. Leave the template blank here. If you run locally later against an existing PostgreSQL volume, supply its current password under `Parameters:catalog-password`. Changing the input doesn't rotate a password in an initialized database.

```bash
aspire-academy start deploy-parameters-in-prod
# Wire the password input, then publish again.
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/parameters
aspire-academy check
```

Find `CATALOG_PASSWORD` in the new `.env`. Can you trace it to each of its three consumers in the Compose file without looking at the AppHost?
