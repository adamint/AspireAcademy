---
title: "On call: Bazaar under failure"
order: 1
xp: 25
challenge: capstone-production-incident
---

Reproduce the incident reports in the task before changing code. Start with one stock lookup, one order, and one price change on a healthy run. Save their status codes, the supplier's attempt counts, and the order's trace ID. You need a baseline to tell whether a later change fixed a failure or just stopped sending traffic.

Run `aspire start --isolated` from the capstone workspace with Docker up. `web` serves the storefront, `api` handles the catalog and orders, and `worker` dispatches orders from RabbitMQ. Use the endpoints from the dashboard, not ports from yesterday's run.

- Use `supplier`'s `POST /faults` and `GET /faults/stats` as described in `Bazaar.Supplier/README.md`. Reset to `none` between experiments.
- `POST /orders` accepts `{"productId":2,"quantity":3}`. Read `/development/orders/recent/2/3` before and after `POST /development/orders/replay/2/3`. The replay republishes the same business ID; it does not create a second order.
- Use `PUT /products/2/price` with `{"price":53.75}` after warming `GET /products`. Measure the first read after the write, not the read after restarting the API.
- Run `aspire resource worker stop`, test order acceptance, then run `aspire resource worker start`. Use the same [resource commands](https://aspire.dev/reference/cli/commands/aspire-resource/) on `postgres`; compare `web`'s `/diagnostics/catalog/alive` and `/diagnostics/catalog/health` while Postgres is off.
- Run `aspire resource messaging stop` and place an order. Run `aspire resource messaging start` and look for that order's dispatch without placing or replaying it again.

An order can be in Postgres even though RabbitMQ never received it. A transactional outbox saves the order and the intent to publish in the same commit, so a relay can pick up unsent work after RabbitMQ returns. If the relay publishes and then crashes before marking the message sent, it can publish again. The consumer still has to handle duplicates. See [Publish and consume messages](/tracks/integrations/04-messaging/).

<div class="predict">

**Predict:** `POST /orders` returns 202 while dispatch is stopped. Which of these can you prove from that response alone: the API accepted the order, a worker saw it, or the dispatch was recorded?

<details><summary>Check your answer</summary>

Only that the API accepted it. Check the order row and the worker trace to establish what happened next. A successful response from an earlier hop isn't evidence that a later hop finished.

</details>
</div>

Pick one report, reproduce it, and record what would falsify your diagnosis. If the evidence conflicts, use [Follow the failing request](/tracks/capstone/02-debugging/).

Before grading, start any resources you stopped with `aspire resource <name> start` (`worker`, `messaging`, or `postgres`) and reset the supplier to `none`. From the capstone workspace, run `aspire stop`, then `aspire-academy check`. The grader starts its own run.
