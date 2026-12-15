---
title: Make order retries safe across instances
order: 4
xp: 30
challenge: resilience-idempotency
---

Send the same `Idempotency-Key` and order twice. Bazaar returns two order IDs. Fix `OrderIdempotency.cs` so a retry returns the original ID, including across an API restart. Reusing the key with a different payload must fail rather than accepting the wrong order.

The key is optional. A valid order without one still returns 202, but the client can't safely replay it. A key doesn't make a missing product or a nonpositive quantity valid.

### Store the decision with the write

The key names the caller's intent, not the transport attempt. Two identical payloads with distinct keys might be two intentional orders. Two calls with the same key and different payloads are a conflict, not a cache hit. In a multi-tenant API, scope the unique key to the authenticated caller and the operation, and choose a retention window that covers expected retries. Bazaar has one order namespace.

“Check the database, then insert” races: two callers can both see nothing. The uniqueness constraint is the arbiter, and storing the key on the order itself commits the decision with the effect. Compare the payload and read the winner's ID when the insert loses. In Postgres read committed mode, use a separate query for that read; a competing insert can conflict with `ON CONFLICT DO NOTHING` even though its row wasn't visible in that insert's statement snapshot.

Bazaar republishes the same order ID on a replay. That can repair a failed publish after the database commit, but it doesn't make Postgres and RabbitMQ one transaction. If no caller retries, the order can stay pending. A transactional outbox would save the event with the order and retry delivery independently. Even then the [consumer must handle redelivery](/tracks/integrations/04-messaging/).

<div class="predict">

**Predict:** Why doesn't a lock around a singleton dictionary fix two requests landing on different API replicas?

<details><summary>Check your answer</summary>

Each process acquires its own lock and checks its own empty dictionary. Both can insert; replacing either process also erases its record of accepted keys. A durable shared uniqueness constraint arbitrates across both.

</details>
</div>

Run `dotnet .academy/academy.cs check`. Look for the replay check after the API restart and the check that races four submissions with a fresh key.
