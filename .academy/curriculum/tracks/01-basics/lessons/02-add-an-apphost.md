---
title: Add an AppHost
order: 1
xp: 20
challenge: basics-add-apphost
---

Put `Bazaar.Api` (`GET /products`) and `Bazaar.Web` (the storefront) under one AppHost. Both need an HTTP endpoint; only `web` should be marked external. Leave `ApiBaseUrl` alone for now. `AcademyFixtures.cs` belongs to the grader.

## Read the model

An AppHost describes resources and the annotations attached to them. A project resource identifies what to run; endpoint annotations describe how to reach it. Marking an existing endpoint external expresses ingress intent. It doesn't create a listener, add authentication, or block local access to other endpoints.

You might see `AddProject<T>()` in older AppHosts. It uses metadata generated from a project reference and is obsolete in Aspire 17. `AddDotnetProject` from `Aspire.Hosting.Dotnet` takes the project path instead. During a local run, DCP launches the service process and allocates its endpoints. A proxied endpoint has two sides: the port callers reach and the port the process listens on. With no fixed port, Aspire can pick a different one on the next run. See [inner-loop networking](https://aspire.dev/fundamentals/networking-overview/).

<div class="predict">

**Predict:** `aspire describe api` shows a URL different from `http://localhost:5100` in `Bazaar.Web/appsettings.json`. Will adding the API to the AppHost update that setting?

<details><summary>Check your answer</summary>

No. The URL in the running model tells you where Aspire is serving the endpoint; it doesn't rewrite application files. A port Aspire allocates isn't a contract across runs.

</details>
</div>

Run `dotnet .academy/academy.cs check`. To see the difference between the model and the fixed URL, run `aspire run`, then `aspire describe api` in a second terminal. Compare its endpoint with `ApiBaseUrl` and stop the AppHost when you're done.
