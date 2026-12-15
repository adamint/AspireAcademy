---
title: Building with AI
order: 3
xp: 20
challenge: agent-guardrails
---

An agent needs live evidence to distinguish the 502 in the first lab from a startup failure. [Aspire skills](https://aspire.dev/get-started/ai-coding-agents/) teach an agent to get that evidence through the CLI. [Aspire's MCP server](https://aspire.dev/get-started/aspire-mcp-server/) offers the same kind of evidence through tools: resource state and health, console and structured logs, traces and trace-correlated logs. It can also execute resource commands. The Academy's `aspire-academy` server (`dotnet .academy/academy.cs mcp`) is a different one: it gives you tasks, hints and grading, not live AppHost telemetry.

If you have a supported agent, run `aspire agent init --scope project --mcp` in `operate/`, select your client, and inspect the generated config before loading it. The client starts `aspire agent mcp` over stdio. Top-level `aspire mcp tools` and `aspire mcp call` target MCP tools **provided by running resources**, not the AppHost observability server.

Start Bazaar and ask the agent to call `list_resources` for this AppHost without editing, starting, stopping or restarting anything. To retry the first incident with an agent, clone a second workspace into another folder and run `dotnet .academy/academy.cs start find-the-bug` there: make the failing request yourself, use `list_traces` to find its trace ID, then ask for the statuses at each hop and one log from `list_trace_structured_logs` that backs up the explanation. Check the evidence against the dashboard before accepting a fix.

### Change what it can see and do

The local server doesn't hand environment values to the agent. A secret parameter's name can still appear in the resource list, and logs and span attributes can contain sensitive data if the app records it. Excluding the credential-bearing resource removes that resource and its own logs and telemetry from Aspire MCP. It does not scrub secrets another service logs, hide the resource from the dashboard, or stop an agent with shell access from using other tools. Use throwaway credentials, avoid logging them in the first place, and keep shell, file and command approvals scoped to the task.

<div class="predict">

**Predict:** `api` is excluded from Aspire MCP, but a `web` warning includes a credential received from it. Can the agent still see that credential?

<details><summary>Check your answer</summary>

Yes, through `web`'s warning if that log is exposed. The exclusion is on the resource, not on the value. Remove the credential from the log; don't rely on hiding the source service.

</details>
</div>

Wire the secret and the read-only storefront probe. For a manual run, give the AppHost a throwaway value using `aspire secret set Parameters:catalog-operator-token demo-only`. Stop and start the AppHost to load the updated model. Check that the dashboard still shows both services while the Aspire MCP resource list only shows the intended surface. Approve only the probe if trying it through the agent. Leaving `web` visible doesn't revoke its other built-in commands; keep approval for anything that can change state.

No agent? Once `web` is healthy, run `aspire resource web probe-catalog`. Review the AppHost diff either way: which resource got the credential, which resource is hidden, and what request does the command actually make? Stop the manual run and remove the throwaway value with `aspire secret delete Parameters:catalog-operator-token` if you set it. Run `dotnet .academy/academy.cs check`; it supplies its own value and grades the model and the real command's effect, not what an agent says.
