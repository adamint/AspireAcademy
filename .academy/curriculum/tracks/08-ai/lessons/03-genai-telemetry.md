---
title: Account for model work
order: 3
xp: 20
challenge: ai-genai-telemetry
---

Find the time spent in retrieval versus chat for one `POST /assistant/products`. The outgoing HTTP span can show a slow network call, but the `IChatClient` span can tell you which model was requested and what usage the provider returned. Use the [observability track](/tracks/observability/01-custom-telemetry/) for the OTLP path to the dashboard.

`Aspire.OpenAI` normally adds Microsoft.Extensions.AI telemetry inside its chat pipeline. Opt out before adding `UseOpenTelemetry` yourself, and subscribe to the middleware's activity source. Instrumenting twice can make one model call look like two. When you add a cache later, place telemetry at the provider boundary so a cache hit doesn't masquerade as billed work.

<div class="predict">

**Predict:** A `chat bazaar-chat` span exists, but it has no `gen_ai.usage.input_tokens`. Is its span duration enough to estimate prompt cost?

<details><summary>Check your answer</summary>

No. Usage comes from the response, not from the timer. Verify the provider returned usage and the adapter mapped it; without counts you cannot tell a big prompt from a small prompt that waited in a queue.

</details>
</div>

In Microsoft.Extensions.AI 10.10.0, look for `gen_ai.request.model`, `gen_ai.response.model`, `gen_ai.usage.input_tokens`, and `gen_ai.usage.output_tokens` on the chat span. The fake returns 13 and 7; those numbers don't estimate the actual tokens in your text. Set `EnableSensitiveData` to `false` explicitly: the middleware otherwise reads its default from `OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT`. The check inspects traces, not metrics. It rejects `gen_ai.input.messages`, `gen_ai.output.messages`, and `gen_ai.system_instructions`: you don't need content to count tokens.

Run the check, then open a trace in the dashboard and find the chat span under the API request. Inspect the attributes without turning on sensitive data.
