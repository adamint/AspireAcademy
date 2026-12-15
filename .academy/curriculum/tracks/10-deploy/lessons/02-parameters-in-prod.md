---
title: Pass deployment settings as parameters
order: 2
xp: 20
challenge: deploy-parameters-in-prod
---

Changing `POSTGRES_PASSWORD` on the server alone can leave working DNS and a healthy container, yet both clients get `password authentication failed`. The server and DSNs now have different sources of truth. Trace the declared parameter all the way to its consumers, not just to the service where you set it.

```bash
dotnet ../.academy/academy.cs start deploy-parameters-in-prod   # from deploy/
```

Stay in `deploy/`. After wiring the release inputs, republish:

```bash
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/parameters
```

| Look in | Expect |
|---|---|
| `web.environment.Store__Name` | `${STORE_NAME}` |
| `postgres.environment.POSTGRES_PASSWORD` | `${CATALOG_PASSWORD}` |
| `api` and `worker` under `environment.ConnectionStrings__catalogdb` | Both DSNs use `${CATALOG_PASSWORD}` |
| `.env` beside `docker-compose.yaml` | `CATALOG_PASSWORD=` with no value; no separate `POSTGRES_PASSWORD` input |

A secret declaration tells Aspire how to treat the parameter. It doesn't encrypt a literal you put into the AppHost, a Dockerfile or `.env`. Keep deployment-specific values outside the build (twelve-factor config), then give each consumer the same input to prevent config drift. See [external parameters](https://aspire.dev/fundamentals/external-parameters/) for how Aspire resolves run-time inputs.

<div class="predict">

**Predict:** The password works with local user secrets. The Compose template ships with an empty `CATALOG_PASSWORD=`. Did publish fail?

<details><summary>Check your answer</summary>

No. The model declares the input, the artifact references it and the deployment supplies the value. Local user secrets aren't part of the release.

</details>
</div>

<div class="predict">

**Predict:** A filled `.env` was committed. Does replacing it with the blank template fix the leak?

<details><summary>Check your answer</summary>

No. Rotate the exposed password and remove the filled file from version control. Making the template blank doesn't invalidate the old value or erase it from history.

</details>
</div>

Run `dotnet ../.academy/academy.cs check`. Compare the two DSNs character for character around `Password=` before you look for a typo in the supplied password.
