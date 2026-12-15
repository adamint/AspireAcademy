---
title: Diagnose a worker that exits in Compose
order: 3
xp: 20
challenge: deploy-fix-broken
---

The API accepts a new order in Compose, but the worker exits before subscribing. The same order path works under `aspire run`. Save the broken artifact before changing anything:

```bash
dotnet ../.academy/academy.cs start deploy-fix-broken   # from deploy/
aspire publish --apphost ./Bazaar.AppHost/Bazaar.AppHost.csproj -o ./aspire-output/before
```

Compare `api.environment` and `worker.environment`, then check what the worker reads at startup. A missing input, an address on the wrong network and a dependency that isn't ready can all prevent processing; they leave different evidence. Fix the setting at its source. Publish to `./aspire-output/after` and diff the files. Don't patch `docker-compose.yaml`: the next publish would erase that fix.

<div class="predict">

**Predict:** Both services have valid broker addresses, but the worker intermittently fails on a cold start. Would publishing the broker's port help?

<details><summary>Check your answer</summary>

No. Publishing a host port doesn't make the broker accept connections sooner. Look for an actual readiness condition or a bounded connection retry in the worker.

</details>
</div>

<div class="predict">

**Predict:** The storefront responds and a new order returns `202 Accepted`. What still needs to be true before you call the deployment good?

<details><summary>Check your answer</summary>

Read the status of that same order ID and look for `processed`. The API response proves it accepted the request; it doesn't prove the worker consumed the message or wrote the result to PostgreSQL.

</details>
</div>

Run `dotnet ../.academy/academy.cs check` with Docker running. Unlike the first two labs, this runs the deploy pipeline, builds images and starts an isolated Compose project. The grader supplies synthetic release inputs, reads a real catalog product, and checks that a new order reaches `processed`. It tears down its project and volume afterward; the first image build can take longer. A successful `aspire publish` is not a substitute for this smoke check.

## Electives

- [Kubernetes](https://aspire.dev/deployment/kubernetes/): In a separate copy of the app, replace the Compose target with `AddKubernetesEnvironment` from `Aspire.Hosting.Kubernetes` and publish to a different directory. Compare one generated service's port and secret reference with the Compose version. You don't need a cluster to read the generated files.
- [Azure Blob Storage](https://aspire.dev/integrations/cloud/azure/azure-storage-blobs/): In a separate copy, configure an Azure Storage resource with `RunAsEmulator()` and run locally with Docker. Compare the emulator endpoint and the blob client's connection name. No subscription is needed unless you provision the Azure resource.

Compare your before/after Compose diff with the smoke result: identify the change that fixed processing and the checks that show ingress and database configuration stayed intact.
