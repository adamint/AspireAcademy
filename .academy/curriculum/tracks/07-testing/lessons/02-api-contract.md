---
title: Test Bazaar under partial failure
order: 2
xp: 250
challenge: testing-api-contract
---

An order can return 202 and still never be processed. Stop the worker from your test, place an order while it's down, and follow that order through recovery.

## Assert the caller's contract

Read the product list as JSON, not text: field order and whitespace aren't part of the contract. On the missing-product route, use a missing **numeric** ID. A nonnumeric ID can get 404 from routing without ever reaching the lookup, and "any error" can't distinguish a missing product from an outage.

## Pick the fault instead of waiting for it

**Partial failure:** Losing the worker should delay processing, not take the catalog or order intake offline. Use the supplied worker control to stop the consumer and wait for it to exit before sending the request. Keep RabbitMQ running; stopping the broker would test a different failure.

<div class="predict">

**Predict:** The API returns 202 while the worker is down. The order status stays `pending` after it comes back. Can the test conclude that the request survived?

<details><summary>Check your answer</summary>

No. The API can write the pending row and return 202 without publishing a message. The same order ID must become `processed` after the worker resumes.

</details>
</div>

**Deterministic tests:** Control when the worker is down, not how long RabbitMQ takes to deliver. After restart, poll by order ID with a deadline. Retry only `pending`: a 404 or a different order ID is a failure, not another reason to wait. When polling ends, assert that the last status was `processed`. Give each HTTP request its own timeout so a connection problem doesn't look like an order that stayed pending.

Restart the worker in `finally` so a failed assertion doesn't contaminate the shared fixture.

## Override the test input

Pass a non-default name as an [AppHost argument](https://aspire.dev/testing/manage-app-host/#pass-arguments-to-your-apphost) when creating the shared fixture. An assertion on `<h1>` during the outage proves both that the storefront responded and that the name reached the visible page.

<div class="predict">

**Predict:** A test sets `Store__Name` directly on `web` and sees the right heading. Would it fail if the AppHost's parameter binding were removed?

<details><summary>Check your answer</summary>

No. The test supplied the value after the boundary where the bug lives. Pass the input to the AppHost, then observe the heading from the running storefront.

</details>
</div>

Run `dotnet .academy/academy.cs check`. If the copy that drops orders still passes, find the last point your test observes: acceptance, pending, or processing.
