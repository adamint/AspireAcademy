# Bazaar.Supplier

Local test fixture. Don't expose this project in a deployed app.

- `GET /stock` normally returns `{"productId":2,"available":12,"unitPrice":19.95}`.
- `POST /reservations` normally returns 201 with a numeric `reservationId`. A write can be recorded even when the response is 500.
- `GET /health` checks the fixture process, not its simulated upstream state.
- `POST /faults` returns 204. Send `{"mode":"slow","delayMs":3000}` to delay all business calls; `{"mode":"flaky","failFirst":2}` to fail the first two business calls with 500; `{"mode":"error"}` for 500 on every call, or add `errorRate` (0–1) for a deterministic fraction. `down` returns 503 without accepting writes; `none` clears the fault. Each change resets the fault sequence and stats unless you send `"resetStats":false` to preserve the stats.
- `GET /faults/stats` returns `requestCount`, `getCount`, `postCount`, `acceptedReservations`, `timestampsMs` (monotonic relative to startup), `requests` (`method`, `path`, `atMs`), and `growingRetrySpacing` (first three GETs: first gap at least 100ms, second at least 15% longer). Health and control requests don't count.
