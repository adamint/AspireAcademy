---
title: Run the same Bazaar in Staging
order: 5
xp: 20
challenge: config-environments
---

Staging shows the wrong label, but the storefront still serves products. Find the process that owns the input: the AppHost resolves `store-name` before it starts `web`. A settings file in `web` can't override a value the AppHost injects as an environment variable.

Keep the baseline and a small Staging override in source control. Values supplied on one developer's machine are invisible to anyone starting from a clean checkout. Keep the dependencies and code paths the same: a Staging banner rendered from canned data tells you nothing about whether Staging can reach the real catalog.

<div class="predict">

**Predict:** You rename the AppHost launch profile to `staging` but leave its environment variables set to Development. Which settings file wins? Does the storefront's own runtime environment change?

<details><summary>Check your answer</summary>

The AppHost still loads its Development settings. A launch profile name is only a selector; the environment value in the profile selects the settings file. The child process keeps its own environment unless you configure it separately.

</details>
</div>

[Environment names](https://aspire.dev/deployment/environments/) are independent of run versus publish. A Staging AppHost doesn't hide the API's Development-only routes. If you also change the API's environment, check that its readiness probe still points to a route it serves.

Keep HTTPS on the AppHost profile: the local Staging dashboard still requires [secure transport](https://aka.ms/aspire/allowunsecuredtransport) by default. [`aspire secret set --environment Staging`](https://aspire.dev/reference/cli/commands/aspire-secret-set/) selects a secret store, not a launch profile; don't put credentials in the Staging JSON file.

Run `aspire-academy check`. It loads both AppHost configurations, passes the resolved label to the real storefront, and supplies a catalog response without starting Postgres twice. To check the full graph, run `aspire run --launch-profile https`, open `web` from the dashboard, stop that run, then repeat with `aspire run --launch-profile staging`. Compare the heading and verify the same product is listed.
