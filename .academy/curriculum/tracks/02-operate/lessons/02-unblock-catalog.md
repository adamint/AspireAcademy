---
title: Find what's blocking startup
order: 2
xp: 20
challenge: unblock-catalog
---

Start a fresh AppHost after starting the challenge. `web` is waiting, but it isn't the first thing to fix. Use `aspire describe` to see which dependency is holding it up. `aspire wait api --status up --timeout 15` asks whether the process came up; `aspire wait api --status healthy --timeout 15` asks whether its health checks passed. Record which one times out. If a slow build consumes the first timeout, rerun it once the process is up.

<div class="predict">

**Predict:** `api` is up but not healthy. Would restarting `web`, or restarting `api` with the same configuration, make it ready?

<details><summary>Check your answer</summary>

Neither restores the missing input. The first action is on the dependent, and the second just starts the dependency with the same input again. Look at `aspire logs api` before you touch the AppHost.

</details>
</div>

Fix the AppHost so the service receives the setting named in the log. Compare with [health and readiness](/tracks/basics/03-service-defaults/): changing a probe can change the AppHost's status without changing what the service can do.

Stop and start the AppHost to load the new model. `aspire wait web --timeout 30` should now complete. To distinguish process control from model changes, stop the storefront with `aspire resource web stop`, wait with `aspire wait web --status down --timeout 15`, then run `aspire resource web start`. Once it's healthy again, try `aspire resource web restart` on the running resource. These commands operate on the loaded model; they don't reload your AppHost edit.

In 17.0.1, the string-value overload of `AddParameter` supplies the value itself, not an overridable setting. That's different from giving a configuration-backed parameter a local value in AppHost settings. Request the storefront once more, then stop the manual run and run `dotnet .academy/academy.cs check` with its different region.
