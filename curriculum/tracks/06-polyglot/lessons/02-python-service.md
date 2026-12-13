---
title: An optional service went down
order: 2
challenge: polyglot-python-service
---

From the same workspace:

```bash
aspire-academy start polyglot-python-service
```

If Python never starts, `/products` still needs to work. In `Bazaar.AppHost/RecommendationsHosting.cs`, keep the [discovery reference](/tracks/basics/04-service-discovery/) without making recommendations a startup prerequisite. `AddUvicornApp` launches `main:app` at Aspire's allocated target port. Its endpoint is named `http`, even if Aspire configures it to use HTTPS. The sample uses pip, not uv.

In `Bazaar.Api/RecommendationEndpoints.cs`, treat Python's success status and the `productIds` contract as two separate checks. Give the whole downstream call a two-second budget. Keep the incoming cancellation token in that budget, but don't turn a caller disconnect into a dependency failure.

Run `aspire-academy check`. The Python fixture sends one response whose headers arrive immediately but whose body stalls. Does your deadline still apply after the headers?
