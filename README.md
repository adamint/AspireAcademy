# Aspire Academy

**Learn Aspire by building with it.** A community project where you add Aspire to a realistic app, Bazaar, then run it, break it, debug it, test it, add AI features to it and deploy it. Twelve tracks, graded on your own machine, tested with Aspire 17.0.1. Your own AI client can be the tutor.

🎮 **[learnaspire.dev](https://learnaspire.dev)**

- 🧩 **Practical challenges** graded against your real app model, not string matching
- 🤖 **Bring your own AI**: the `aspire-academy` MCP server gives Copilot, Claude Code, Cursor and others your task, hints and grader results
- 💥 **Graded under failure**: checks stop resources, slow down a dependency or rate-limit a fake model, then look at what your app does
- ☁️ **Optional sync** of your progress and skill milestones when you sign in with GitHub

## Practice on your machine

`aspire-academy` is a .NET tool that hands out challenges, grades them locally and runs an MCP server so your own AI client can tutor you.

Every track works on Bazaar. Challenges in a track build on each other in one folder. A new track starts in a sibling folder (`bazaar-operate`, `bazaar-ai`, ...) from a copy of Bazaar prepared for that track, and your previous folder stays as it was. Take basics, operate and integrations in order; tracks 4-11 start from a Bazaar that already has Postgres, Redis and RabbitMQ, so take them in any order. The capstone has its own starter.

You need the .NET 10 SDK and the [Aspire CLI](https://aspire.dev/get-started/install-cli/). From track 3 on you also need a container runtime (Docker or Podman). Polyglot needs Node.js and Python. No track needs a cloud account or a paid model API key.

```bash
dotnet tool install -g AspireAcademy.Tool

aspire-academy list
aspire-academy start basics-add-apphost   # creates ./bazaar with the starter
cd bazaar
aspire-academy task                       # what to do
aspire-academy check                      # grade it
aspire-academy hint                       # stuck? one hint at a time
```

`start` tries to make an initial Git commit for the starter. If Git is unavailable or takes too long, the workspace is still ready.

`check` prints the workspace, then builds and runs its code as your user. Only check workspaces you trust. Use `check --quick` to check the app model without starting resources or recording a pass.

### Use your AI client as the tutor

`aspire-academy mcp` is a stdio MCP server. It gives your AI client the current task and lesson, hints one at a time, the grader, your progress and the matching aspire.dev links, and it can start a challenge for you. The server never calls a model itself.

`get_task` shows the workspace path, how the server found it, and the current challenge without running anything. If it shows a last-started workspace rather than the launch folder, `run_check` needs that absolute path as its `workspace` argument.

**GitHub Copilot CLI** (tested): add it to `~/.copilot/mcp-config.json`, or run `/mcp add` in a session.

```json
{
  "mcpServers": {
    "aspire-academy": { "type": "local", "command": "aspire-academy", "args": ["mcp"], "tools": ["*"] }
  }
}
```

**VS Code, Copilot agent mode** (tested): `.vscode/mcp.json` in your workspace, or `MCP: Open User Configuration` for every workspace.

```json
{
  "servers": {
    "aspire-academy": { "type": "stdio", "command": "aspire-academy", "args": ["mcp"] }
  }
}
```

**Claude Code** (not tested yet):

```bash
claude mcp add --scope user aspire-academy -- aspire-academy mcp
```

**Cursor** (not tested yet): `~/.cursor/mcp.json` or `.cursor/mcp.json`.

```json
{
  "mcpServers": {
    "aspire-academy": { "command": "aspire-academy", "args": ["mcp"] }
  }
}
```

Start with a read-only prompt to check the setup: "Tell me which Aspire Academy folder and challenge you see. Don't edit or run a check." Then work normally. If your client says it can't find `aspire-academy`, put the absolute path from `which aspire-academy` (`(Get-Command aspire-academy).Source` in PowerShell) in `command`. Clients don't expand `~`. Your client uses its own model and credits; the Academy never calls a model.

Progress is saved on your machine. To sync it to learnaspire.dev, sign in with GitHub:

```bash
aspire-academy login    # prints a code to enter at github.com/login/device
aspire-academy status   # your progress and next challenge
```

Challenges you passed before signing in sync the next time you run `login` or `check`.

### Working on challenges

Challenges live in `curriculum/tracks/<track>/challenges/<id>/`:

- `challenge.yaml` has the task, hints, links and checks.
- `starter/` (optional) holds files the challenge hands you, like a test project.
- `solution/` holds only the files this challenge changes. A challenge's starter is the track's `app/` plus every earlier challenge's `starter/` and `solution/`, plus its own `starter/`.
- `wrong/<name>/` is a deliberately wrong solution layered on top of the solution. It has to build and then fail a real check.

See [maintainer grading commands](CONTRIBUTING.md#maintainer-grading-commands) to check solution and wrong variants.

## How it's built

| Part | What |
|------|------|
| `aspire-academy` tool | .NET tool: challenges, local grader (`Aspire.Hosting.Testing`), MCP server |
| Site | Astro and Starlight, styled like aspire.dev. Lessons are static; sign-in and progress call the API |
| API | C# minimal API: GitHub sign-in, progress sync and skill milestones |
| Data | Azure Cosmos DB (free tier), emulator locally |
| Orchestration | Aspire 17 AppHost (`apphost.cs`) |

The server never calls an AI model. Tutoring happens in your own AI client through the MCP server.

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), Node.js 24, the [Aspire CLI](https://aspire.dev/docs/get-started/setup-tooling) and Docker (for the Cosmos DB emulator).

```bash
git clone https://github.com/adamint/AspireAcademy.git
cd AspireAcademy
aspire run
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for tests, signing in locally and how the code is laid out.

Production runs on Azure Container Apps (the API, scaled to zero when idle), Cosmos DB's free tier and Static Web Apps, behind Cloudflare. `deploy/deploy.sh` does the whole deploy, and the Deploy workflow runs it after CI passes on `main`.

## License

MIT
