---
title: Retrieve before answering
order: 2
xp: 20
challenge: ai-rag
---

Get the index writer out of the request path. `ingest` reads the Postgres catalog, embeds product names in one batch, and upserts points into [Qdrant](https://aspire.dev/integrations/databases/qdrant/qdrant-host/) under stable product IDs. If a repeat job writes the same IDs, it updates those rows rather than adding duplicates. This lab indexes a startup snapshot; a live catalog also needs an update and deletion path.

The API embeds the user's question and retrieves the closest eligible record. The index and query must use the same embedding space: matching vector dimensions are necessary, not sufficient. A replacement model can produce the same number of floats with different meanings. Build a new index before switching both writer and reader. The fake uses stable token hashes, not semantic similarity; the threshold here is for the exercise, not a production default.

<div class="predict">

**Predict:** Qdrant is healthy and ingestion started, but the first search sometimes finds nothing. Would waiting for Qdrant fix it?

<details><summary>Check your answer</summary>

No. Readiness says Qdrant can accept requests. The API needs the worker to exit successfully after its writes are searchable; that still makes no promise that Qdrant stays reachable later.

</details>
</div>

Only send retrieved text to chat if a candidate clears the threshold. Assign `productIds` from the row returned by Qdrant, not from generated text. Keep policy in a fixed system message and serialize the question and record as JSON in the user message. The lab fixture adds a vase with an instruction in its name before indexing. The fake follows it only if you promote it to the system message. That proves where the content went, not that a real model will always ignore it. Filter records by access before retrieval results reach the model, and enforce tool permissions in code.

Run `dotnet .academy/academy.cs check`. Compare two ordinary catalog queries, the vase, and a miss. A plausible answer on the miss is a bug, not better model quality.
