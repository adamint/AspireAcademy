---
title: Fix a missing TypeScript AppHost method
order: 3
xp: 20
---

Reading only. The labs use the C# AppHost; don't scaffold a second one.

<div class="predict">

**Predict:** You add `Aspire.Hosting.JavaScript` to `Bazaar.AppHost.csproj` and restore. Why is `addViteApp` still missing from the SDK imported by `Bazaar.TypeScript/apphost.mts`?

<details><summary>Check your answer</summary>

The .csproj and `aspire.config.json` describe different AppHosts. The TypeScript SDK is generated from the TypeScript host's own integrations. Editing `.aspire/modules/aspire.mts` would leave its inputs wrong and the next restore would overwrite the edit.

</details>
</div>

Open [Add and restore integrations](https://aspire.dev/app-host/typescript-apphost/#add-and-restore-integrations). Find `packages` in the example and identify which SDK `aspire restore --apphost Bazaar.TypeScript/apphost.mts` would regenerate if both hosts existed.
