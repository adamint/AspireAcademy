# Aspire Academy

**Master Aspire through play.** A gamified learning platform that teaches [Aspire](https://aspire.dev/docs/get-started/aspire-overview) through interactive lessons, code challenges, quizzes, and an AI tutor.

🎮 **[learnaspire.dev](https://learnaspire.dev)**

## What is this?

Aspire Academy is a full-stack web app that walks you from `aspire run` to reading the Aspire source code. Each lesson explains *why* a concept matters before showing the API, and code challenges have you wire real Aspire apps — not toy examples.

- 📖 **158 lessons** across 6 worlds — from app hosting basics to custom resources and deployment
- 🧩 **30 code challenges** with an in-browser editor and automated validation
- 📝 **18 quiz sets** with instant feedback
- 🤖 **AI Tutor** — context-aware hints, code review, and chat powered by GPT-4o
- 🏆 **Gamification** — XP, levels, achievements, streaks, leaderboards, and weekly challenges

## Practice on your machine

> Aspire Academy is being relaunched as a community project, with practical tracks graded on your own machine. The `aspire-academy` tool and the first track ("Add Aspire to an existing app") are here now. The rest is on the way.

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

`check` doesn't look at your code as text. It builds your AppHost, loads it with `Aspire.Hosting.Testing` and checks the real app model: resources, references, endpoints, environment variables and parameters. Some challenges also start the app and check that it's healthy and serving the right pages. The same AppHost always gets the same result.

To use it with Copilot, Claude Code, Cursor or any other MCP client, add a stdio server that runs `aspire-academy mcp` from your workspace. For example, in `.vscode/mcp.json`:

```json
{
  "servers": {
    "aspire-academy": { "type": "stdio", "command": "aspire-academy", "args": ["mcp"] }
  }
}
```

Your AI client gets tools for the current task and lesson, hints, running the grader, your progress and the relevant aspire.dev links.

### Working on challenges

Challenges live in `curriculum/tracks/<track>/challenges/<id>/`:

- `challenge.yaml` has the task, hints, links and checks.
- `solution/` holds only the files this challenge changes. The starter for a challenge is the track's `app/` plus every earlier challenge's `solution/`.
- `wrong/<name>/` is a deliberately wrong solution layered on top of the solution. It has to build and then fail a real check.

`dotnet run --project AspireAcademy.Tool -- verify` grades every solution and wrong solution. CI runs the same thing through `dotnet test AspireAcademy.Tool.Tests --filter Category=Challenges`. Set `ASPIRE_ACADEMY_CURRICULUM=$PWD/curriculum` to point a local build at your edits.

## Tech stack

| Layer | Tech |
|-------|------|
| Orchestration | Aspire AppHost |
| Backend | C# Minimal APIs, EF Core, PostgreSQL |
| Frontend | React, Vite, Chakra UI |
| AI | OpenAI / Azure AI Foundry |
| Deployment | Azure Container Apps via `aspire deploy` |

## Quick start

```bash
git clone https://github.com/adamint/AspireAcademy.git
cd AspireAcademy

# Set your AI key (optional — only needed for AI Tutor)
aspire secret set ConnectionStrings:openai "Key=sk-your-key"

# Start everything
aspire run
```

See [SETUP.md](SETUP.md) for detailed configuration and [CONTRIBUTING.md](CONTRIBUTING.md) for development workflow.

## Deployment

Auto-deploy is paused while the relaunch is in progress. See [DEPLOYMENT.md](DEPLOYMENT.md) for the old setup.

## License

MIT
