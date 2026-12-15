---
name: add-feature
description: "Adds features to Aspire Academy: API endpoints, site pages and components, grader CLI commands (`.academy/academy.cs`), grader checks, and curriculum (lessons, challenges, quizzes). USE FOR: implementing features, adding endpoints, pages, check types or challenges, writing unit/API tests. DO NOT USE FOR: site browser tests (use add-e2e-tests), adversarial testing (use adversarial-tester)."
---

# Add a feature

Read CONTRIBUTING.md first. It has the layout, test commands and the challenge format.

## Where things go

- **API** (`AspireAcademy.Api`): minimal API endpoints in `Endpoints/` and `Auth/`, XP and achievements in `Gamification/Progression.cs`, Cosmos DB documents in `Data/`. The server decides XP from recorded results; never trust a client-sent XP value. Add a test to `AspireAcademy.Api.Tests/ApiTests.cs`.
- **Site** (`site/`): Astro and Starlight. Lessons are static. Anything that needs the API is a small client script using `src/lib/api.ts`. Keep the aspire.dev look (`src/styles/`). Run `npx astro check` and the Playwright smoke tests.
- **Tool** (`AspireAcademy.Tool`): CLI commands in `Academy.cs` and `Program.cs`, MCP tools in `Mcp/AcademyTools.cs`, grading in `Grading/`. Add tests to `AspireAcademy.Tool.Tests`.
- **New check type**: add it to `CheckTypes` in `AspireAcademy.Grader.Runner/CheckModels.cs`, implement it in `Assertions.cs`, and test it in `AssertionsTests.cs`.
- **Curriculum**: lessons, challenges and quizzes in `curriculum/tracks/<track>/`. Every challenge needs a solution that passes and at least one wrong solution that fails a real check. Run `dotnet run --project AspireAcademy.Tool -- verify <id>`.

## Rules

- Aspire 17 APIs. It's "Aspire", never ".NET Aspire".
- No AI calls on the server. Tutoring goes through the MCP server.
- Don't add services or abstractions a feature doesn't need.
