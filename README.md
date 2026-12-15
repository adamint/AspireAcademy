# Aspire Academy

**Learn Aspire by building with it.** A community project where you add Aspire to a realistic app, Bazaar, then run it, break it, debug it, test it, add AI features to it and deploy it. Twelve tracks, graded on your own machine, tested with Aspire 17.0.1. Your own AI client can be the tutor.

🎮 **[learnaspire.dev](https://learnaspire.dev)**

- 🧩 **Practical challenges** graded against your real app model, not string matching
- 🤖 **Bring your own AI**: the Academy's MCP server gives Copilot, Claude Code, Cursor and others your task, hints and grader results
- 💥 **Graded under failure**: checks stop resources, slow down a dependency or rate-limit a fake model, then look at what your app does
- ☁️ **Optional sync** of your progress and skill milestones when you sign in with GitHub

## Practice on your machine

You need the .NET 10 SDK (or later) and the [Aspire CLI](https://aspire.dev/get-started/install-cli/). From track 3 on you also need a container runtime (Docker or Podman). Polyglot needs Node.js and Python. No track needs a cloud account or a paid model API key. Git is optional.

Get a workspace:

```bash
git clone --depth 1 -b workspace https://github.com/adamint/AspireAcademy.git aspire-academy
cd aspire-academy
```

No Git? Download and unzip [workspace.zip](https://github.com/adamint/AspireAcademy/archive/refs/heads/workspace.zip) instead.

Every command runs the grader that ships in the workspace, from the workspace root. From a track folder, use `../.academy/academy.cs` instead. The first command compiles the grader, which takes a few seconds; after that it's about a second.

```bash
dotnet .academy/academy.cs list
dotnet .academy/academy.cs start basics-add-apphost   # creates ./basics with the starter
dotnet .academy/academy.cs task                       # what to do
dotnet .academy/academy.cs check                      # grade it
dotnet .academy/academy.cs hint                       # stuck? one hint at a time
dotnet .academy/academy.cs next                       # start the next unfinished challenge
```

The rest: `start [<id>]`, `check --quick` (model checks only, without starting resources or recording a pass), `hint <n>`, `status`, `sync`, `login`, `logout` and `mcp`. `sync` updates the grader. `start` and `next` do that for you, and it never touches your code.

Every track works on Bazaar. Each track has its own folder in the workspace (`basics/`, `operate/`, `ai/`, ...), created by `start` from a copy of Bazaar prepared for that track. Challenges in a track build on each other in that folder; `cd basics` to run `aspire run`. Take basics, operate and integrations in order; tracks 4-11 start from a Bazaar that already has Postgres, Redis and RabbitMQ, so take them in any order. The capstone has its own starter.

`check` builds and runs the track's code as your user. Only check code you trust.

The grader is plain source in your workspace, so you can edit it. That's fine: only your own milestones are at stake, and syncing to learnaspire.dev is best-effort.

### Use your AI client as the tutor

`dotnet .academy/academy.cs mcp` is a stdio MCP server named `aspire-academy`. It gives your AI client the current task and lesson, hints one at a time, the grader, your progress and the matching aspire.dev links, and it can start a challenge for you. The server never calls a model itself.

Run one command, like `start`, before your client launches the server, so the first compile is already done.

**VS Code, Copilot agent mode** (tested) and **Claude Code** (not tested yet): the workspace ships `.vscode/mcp.json` and `.mcp.json`. Open the folder and they work.

**GitHub Copilot CLI** (tested): add it to `~/.copilot/mcp-config.json` with the absolute path to your workspace. Clients don't expand `~`.

```json
{
  "mcpServers": {
    "aspire-academy": { "type": "local", "command": "dotnet", "args": ["/absolute/path/to/aspire-academy/.academy/academy.cs", "mcp"], "tools": ["*"] }
  }
}
```

**Cursor** (not tested yet): the workspace ships `.cursor/mcp.json` too.

Start with a read-only prompt to check the setup: "Tell me which Aspire Academy folder and challenge you see. Don't edit or run a check." Then work normally. Your client uses its own model and credits; the Academy never calls a model.

Progress is saved on your machine. To sync it to learnaspire.dev, sign in with GitHub:

```bash
dotnet .academy/academy.cs login    # prints a code to enter at github.com/login/device
dotnet .academy/academy.cs status   # your progress and next challenge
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
| Grader | `AspireAcademy.Tool`, shipped as source in the `workspace` branch: challenges, local grader (`Aspire.Hosting.Testing`), MCP server |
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
