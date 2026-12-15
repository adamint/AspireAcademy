# Aspire Academy workspace

Your copy of [Aspire Academy](https://learnaspire.dev). Lessons are on the site; this folder holds your code and the grader.

You need the .NET 10 SDK (or later) and the [Aspire CLI](https://aspire.dev/get-started/install-cli/). Container tracks also need Docker or Podman.

```bash
dotnet .academy/academy.cs start    # creates ./basics with the first challenge
dotnet .academy/academy.cs check    # grade it
dotnet .academy/academy.cs hint     # one hint at a time
dotnet .academy/academy.cs next     # the next challenge
dotnet .academy/academy.cs help     # everything else
```

The first command compiles the grader, which takes a few seconds. `start` and `next` also update the grader (`.academy/`); they never touch your track folders.

Each track gets its own folder (`basics/`, `operate/`, ...). `cd` into it to run `aspire run`.

**AI tutor:** VS Code (`.vscode/mcp.json`), Claude Code (`.mcp.json`) and Cursor (`.cursor/mcp.json`) pick up the Academy's MCP server when you open this folder. For Copilot CLI, see [the setup](https://github.com/adamint/AspireAcademy#use-your-ai-client-as-the-tutor).

`.academy/` is plain source, so you can read how you're graded, or edit it. Only your own milestones are at stake.
