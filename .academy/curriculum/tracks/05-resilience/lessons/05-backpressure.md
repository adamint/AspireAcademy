---
title: Reject work before the queue grows
order: 5
xp: 25
challenge: resilience-backpressure
---

One report takes 1.5 seconds and the worker runs one at a time. Thirteen simultaneous submissions can all get 202 even when the last one won't finish for almost 20 seconds. Keep one report in progress and two waiting; reject the rest promptly with 429 and `Retry-After`.

### Bound admission, not just the buffer

Moving a backlog out of the channel and into requests waiting on `WriteAsync` doesn't remove it. Each waiting request still takes memory and can time out at the caller before admission. Decide whether to admit before returning 202. On a drop-mode channel `TryWrite` can report success even when a job was discarded; an accepted job must still be there for the worker. See [bounded channel modes](https://learn.microsoft.com/dotnet/core/extensions/channels#full-mode-behavior).

Return early when there is no space. `Retry-After` is advice in seconds here, not a capacity reservation. If a batch of callers retries at precisely that instant, it can overwhelm the process again; clients still need a cap and jitter. This queue is in-process, so restarting loses queued jobs and multiple API replicas each have their own limit. Use a durable queue when “accepted” must survive a restart and design admission at the boundary whose capacity you need to protect.

<div class="predict">

**Predict:** The bounded channel is full and its mode is `DropOldest`. A fourth request gets 202. What happened to an earlier caller's 202?

<details><summary>Check your answer</summary>

The oldest waiting job can be evicted to make room. Its caller got an acceptance it can't rely on, even though neither request reported a failure.

</details>
</div>

Run `dotnet .academy/academy.cs check`. Make sure the burst gets fast rejections and the three accepted reports actually finish. Either assertion on its own misses a different class of bug.
