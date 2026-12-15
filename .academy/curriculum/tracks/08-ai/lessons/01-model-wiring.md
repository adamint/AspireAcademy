---
title: Attach a model
order: 1
xp: 20
challenge: ai-model-wiring
---

Make `/assistant/echo` call the supplied `Bazaar.FakeModel`. A URL copied from the dashboard works until Aspire allocates a different port. The API needs the AppHost's endpoint, the key, and the model name under one stable connection name: `chat`.

Treat the model as a backing service. When the replacement speaks the same HTTP and authentication contract, change the AppHost, not the API binary. The grader changes the dummy key to catch clients that quietly keep using the old value. Use the [secrets lab](/tracks/config/03-secrets/) for real developer credentials; neither the dummy value nor a live key belongs in client code.

<div class="predict">

**Predict:** The fixture is healthy, and the API connects to it, but authentication now fails after a key rotation. What did a green readiness check actually prove?

<details><summary>Check your answer</summary>

It proved the fixture served its health route, not that the API received the current credential. Check the named connection and the secret reference, not the allocated port.

</details>
</div>

### What can replace the fake?

| Provider | Where the 17.0.1 wiring changes |
| --- | --- |
| OpenAI or compatible gateway | [`Aspire.Hosting.OpenAI`](https://aspire.dev/integrations/ai/openai/openai-host/) models the account with `AddOpenAI`; its `AddModel` child supplies the model name. Use `WithEndpoint` for a compatible gateway and `WithApiKey` to attach your own secret parameter. The consuming `Aspire.OpenAI` package is a preview (`17.0.1-preview.1.26602.2`). |
| GitHub Models | `Aspire.Hosting.GitHub.Models` only goes through 13.5.4 on the package feed. Don't add it to this AppHost. Use the [GitHub Models inference endpoint](https://docs.github.com/en/rest/models/inference) as an OpenAI-compatible connection with the matching model ID and a token scoped for inference. |
| Azure OpenAI and Microsoft Foundry | Use [`Aspire.Hosting.Azure.CognitiveServices`](https://aspire.dev/integrations/cloud/azure/azure-openai/azure-openai-host/) for an Azure OpenAI deployment, or the [`Aspire.Hosting.Foundry` preview](https://aspire.dev/integrations/ai/foundry/foundry-host/) for Foundry. `Aspire.Hosting.Azure.AIFoundry` and `Aspire.Azure.AI.OpenAI` are older package lines. For cloud Entra authentication use the [`Aspire.Azure.AI.Extensions.OpenAI` preview](https://aspire.dev/integrations/ai/foundry/foundry-connect/); the client registration changes, but code that consumes `IChatClient` needn't know how it authenticated. |

The grader checks wiring, telemetry, resilience, and how Bazaar handles fake responses. It doesn't judge model quality. Aspire Academy's server makes no model calls; only your local app talks to the fixture. For coding agents and Aspire MCP, use [Building with AI](/tracks/operate/03-building-with-ai/).

Run `dotnet .academy/academy.cs check` before changing providers. Don't put real credentials in a graded folder.

### Elective: run Ollama locally

Use a separate copy of `ai/`. This downloads an Ollama image and model weights; neither is needed for grading.

```bash
dotnet add Bazaar.AppHost/Bazaar.AppHost.csproj package CommunityToolkit.Aspire.Hosting.Ollama --version 17.0.0
```

In the AppHost, before `Build`, add the [Ollama resource and model](https://aspire.dev/integrations/ai/ollama/ollama-host/):

```csharp
var ollama = builder.AddOllama("ollama").WithDataVolume();
ollama.AddModel("smollm2:135m");
```

```bash
aspire run
```

Wait for the model resource to be ready and copy the `ollama` HTTP URL from the dashboard. Substitute that URL below. Use Ollama's native API here so you can test the model without changing Bazaar's fake connection.

```bash
curl -sS http://localhost:<ollama-port>/api/chat \
  -H 'Content-Type: application/json' \
  -d '{"model":"smollm2:135m","messages":[{"role":"user","content":"Name an item you might find on a desk."}],"stream":false}'
```

Stop with Ctrl+C. Keep the fake for all checks; sample answers from Ollama aren't test expectations.
