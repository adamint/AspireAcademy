---
title: Pass an API key without committing it
order: 3
challenge: config-secrets
---

Bazaar's store name can live in `appsettings.json`. A payment API key can't. Putting the key there makes it easy to share by accident, and deleting it in the next commit doesn't take it out of Git history. Keep the name of the input in the AppHost and supply its value on the machine that runs Bazaar.

## Mark the input as secret

The AppHost needs to know which inputs are sensitive. This is what a secret parameter for an email provider would look like:

```csharp
var emailKey = builder.AddParameter("email-key", secret: true);
mailer.WithEnvironment("Email__ApiKey", emailKey);
```

Use that pattern for `payments-key` and `api`. Only the API gets the key. The AppHost reads `Parameters:payments-key`; the API reads `Payments:ApiKey`, with `__` in the environment variable standing in for `:`. These names don't have to match. One is an input to the AppHost and the other is part of the API's own configuration.

`secret: true` tells Aspire to treat the parameter as sensitive. It doesn't encrypt the value in the process environment or stop your code from logging it. In this exercise, add a development-only route that returns whether the key is configured. It should never return the key itself. Bazaar isn't going to call a payment provider yet.

## Set a value locally

Run `aspire secret set` for the **AppHost**, not `Bazaar.Api`. If you leave off the value, the CLI prompts for it instead of putting it in the command line. The default environment is Development. The AppHost already has a `UserSecretsId`, so the value goes into the local user secrets store, outside the workspace.

User secrets aren't encrypted. They're for local development, not a place to keep production credentials. In a deployed environment, supply the key through that environment's secret store. The API can keep reading the same configuration key either way.

See [external parameters](https://aspire.dev/fundamentals/external-parameters/) and [`aspire secret set`](https://aspire.dev/reference/cli/commands/aspire-secret-set/).

## Try it

```bash
aspire secret set Parameters:payments-key --apphost Bazaar.AppHost/Bazaar.AppHost.csproj
aspire run
```

Enter a fake value such as `bazaar-dev-placeholder` when prompted. Once `api` is healthy, run `curl http://localhost:5310/payments/configured`. You should see `{"configured":true}`. Stop the app and run `aspire-academy check`. It supplies a different fake key and checks both the secret declaration and the value sent to the API.
