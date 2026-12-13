# Aspire Academy

**Learn Aspire by building with it.** A community project where you add Aspire to a realistic app, Bazaar, and keep evolving it: service defaults, service discovery, parameters, data, deployment and more. Your work is graded on your own machine, and your own AI client can be the tutor.

🎮 **[learnaspire.dev](https://learnaspire.dev)**

- 🧩 **Practical challenges** graded against your real app model, not string matching
- 🤖 **Bring your own AI**: the `aspire-academy` MCP server gives Copilot, Claude Code, Cursor and others your task, hints and grader results
- 🏆 **XP, levels, achievements, streaks and leaderboards** when you sign in with GitHub

## Practice on your machine

`aspire-academy` is a .NET tool that hands out challenges, grades them locally and runs an MCP server so your own AI client can tutor you. Every track works on the same sample app, Bazaar.

```bash
dotnet tool install -g AspireAcademy.Tool

aspire-academy list
aspire-academy start basics-add-apphost   # creates ./bazaar with the starter
cd bazaar
aspire-academy task                       # what to do
aspire-academy check                      # grade it
aspire-academy hint                       # stuck? one hint at a time
```

`check` doesn't look at your code as text. It builds your AppHost, loads it with `Aspire.Hosting.Testing` and checks the real app model: resources, references, endpoints, environment variables, parameters, volumes and commands. Some challenges also start the app and check that it's healthy and serving the right pages, check the publish model instead of the run model, or run your integration tests. The same AppHost always gets the same result.

### Use your AI client as the tutor

`aspire-academy mcp` is a stdio MCP server. It gives your AI client the current task and lesson, hints one at a time, the grader, your progress and the matching aspire.dev links, and it can start a challenge for you. The server never calls a model itself.

The server finds your workspace from the folder your client starts it in, or else the last workspace you started, so one global config is enough.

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

Then ask something like "start the basics-add-apphost Aspire Academy challenge in ~/bazaar and give me a hint when I'm stuck". If your client says it can't find `aspire-academy`, put the absolute path from `which aspire-academy` (`where aspire-academy` on Windows) in `command`. Clients don't expand `~`.

Progress is saved on your machine. To earn XP and show up on the leaderboard, sign in with GitHub:

```bash
aspire-academy login    # prints a code to enter at github.com/login/device
aspire-academy status   # your level, XP and streak
```

Challenges you passed before signing in sync the next time you run `login` or `check`.

### Working on challenges

Challenges live in `curriculum/tracks/<track>/challenges/<id>/`:

- `challenge.yaml` has the task, hints, links and checks.
- `starter/` (optional) holds files the challenge hands you, like a test project.
- `solution/` holds only the files this challenge changes. A challenge's starter is the track's `app/` plus every earlier challenge's `starter/` and `solution/`, plus its own `starter/`.
- `wrong/<name>/` is a deliberately wrong solution layered on top of the solution. It has to build and then fail a real check.

`dotnet run --project AspireAcademy.Tool -- verify` grades every solution and wrong solution. CI runs the same thing through `dotnet test AspireAcademy.Tool.Tests --filter Category=Challenges`. Set `ASPIRE_ACADEMY_CURRICULUM=$PWD/curriculum` to point a local build at your edits.

## How it's built

| Part | What |
|------|------|
| `aspire-academy` tool | .NET tool: challenges, local grader (`Aspire.Hosting.Testing`), MCP server |
| Site | Astro and Starlight, styled like aspire.dev. Lessons are static; sign-in, progress and leaderboards call the API |
| API | C# minimal API: GitHub sign-in, progress, achievements and leaderboards |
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
