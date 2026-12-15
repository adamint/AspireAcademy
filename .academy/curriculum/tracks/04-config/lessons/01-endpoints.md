---
title: Give Bazaar predictable endpoints
order: 1
xp: 20
challenge: config-endpoints
---

Pin the existing API address so a local script can call it across restarts. For a proxied endpoint, `Port` is for the caller; `TargetPort` is for the process. Reserving a predictable front door doesn't require pinning the process's listening port.

The API launch profile already supplies the HTTP listener. A guarded update to a misspelled endpoint name leaves the model unchanged; check the modeled name before assuming the update took effect.

An endpoint's name, whether references advertise it, and whether a deployment publishes it are separate. A second listener on the same process can still serve the same routes. Don't use a name like `diagnostics` as an access control.

<div class="predict">

**Predict:** A caller in the Compose network connects to the API service hostname on `5310`, the local proxy port. What port should it use instead?

<details><summary>Check your answer</summary>

Use the port the process listens on inside the container. Neither the local Aspire proxy nor a published Compose host port is on that path.

</details>
</div>

Use the [networking reference](https://aspire.dev/fundamentals/networking-overview/) to check which settings declare a listener and which only describe it. Run `dotnet .academy/academy.cs check`; keep `config/` as it is for the next lab.
