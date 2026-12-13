# Contributing to Aspire Academy

## What you need

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Aspire CLI](https://aspire.dev/docs/get-started/setup-tooling): `curl -sSL https://aspire.dev/install.sh | bash` on macOS and Linux, or `irm https://aspire.dev/install.ps1 | iex` on Windows
- Node.js 24, for the site
- Docker, for the Cosmos DB emulator

## Run it

```bash
aspire run
```

That starts the Cosmos DB emulator, the API and the site (`astro dev`). The emulator keeps its data between runs. Run `npm install` in `site/` once first. The dashboard link shows up in the terminal.

### Signing in locally

You don't need a GitHub OAuth app for local work. Under `aspire run`, the site's **Sign in** asks for any username and uses the API's dev login. You can call it directly too:

```bash
curl -X POST http://localhost:<api-port>/auth/dev -H 'content-type: application/json' -d '{"login":"ada"}'
```

To point the tool at your local API:

```bash
export ASPIRE_ACADEMY_API=http://localhost:<api-port>
dotnet run --project AspireAcademy.Tool -- login --dev ada
```

To test real GitHub sign-in, create a GitHub OAuth app with device flow enabled and the callback `http://localhost:<api-port>/auth/github/callback`, then:

```bash
aspire secret set Parameters:github-client-id <client id>
aspire secret set Parameters:github-client-secret <client secret>
```

## How the code is laid out

```
apphost.cs                      Aspire 17 AppHost: Cosmos DB, the API and the site
site/                           Astro + Starlight site; lessons come from curriculum/
AspireAcademy.Tool/             The aspire-academy .NET tool (CLI and MCP server)
AspireAcademy.Grader.Runner/    Grader code compiled into the learner's check project
AspireAcademy.Api/              Minimal API: auth, progress, achievements, leaderboards
AspireAcademy.ServiceDefaults/  OpenTelemetry, health checks and resilience
curriculum/
  tracks.yaml                   Tracks, in order
  achievements.yaml             Achievements and what unlocks them
  tracks/<track>/app/           The track's starting app
  tracks/<track>/lessons/       Lessons (Markdown)
  tracks/<track>/challenges/    Challenges (see below)
  legacy/                       The old curriculum, kept as source material
AspireAcademy.Tool.Tests/       Tool tests, plus every challenge's solutions
AspireAcademy.Api.Tests/        API tests with an in-memory store and fake GitHub
```

The tool, the API and the site all read `curriculum/`. The tool bundles it into the package, the API copies the YAML and Markdown into its output, and the site builds lessons into static pages.

## Tests

```bash
dotnet test AspireAcademy.Api.Tests
dotnet test AspireAcademy.Tool.Tests --filter 'Category!=Challenges'   # fast
dotnet test AspireAcademy.Tool.Tests --filter 'Category=Challenges'    # grades every solution, a few minutes
```

None of these need Docker. The API tests swap Cosmos DB for an in-memory store.

For the site:

```bash
cd site
npx astro check
npx playwright test    # builds the site and mocks the API
```

## Writing challenges

Each challenge lives in `curriculum/tracks/<track>/challenges/<id>/`:

- `challenge.yaml` has the task, hints, links and checks.
- `starter/` (optional) holds files the challenge hands you, like a test project.
- `solution/` holds only the files this challenge changes. A challenge's starter is the track's `app/` plus every earlier challenge's `starter/` and `solution/`, plus its own `starter/`.
- `wrong/<name>/` is a deliberately wrong solution layered on top of the solution. It has to build and then fail a real check.

Check types are `resource`, `reference`, `waitsFor`, `endpoint`, `env`, `healthCheck`, `parameter`, `volume` and `command` against the app model, `healthy` and `http` against the running app, and `tests`, which runs `dotnet test` on a project in the workspace. Set `mode: publish` to check the publish model instead (runtime checks aren't allowed there).

Grade behavior, not the look of the wiring. A check list that a plausible wrong answer passes isn't done. What's available:

- `present: false` on a model check means the thing must not exist (a dev-only resource in publish mode, a wait that shouldn't be there). The resource that owns it still has to exist. A negative `waitsFor` without `kind` rules out every kind of wait.
- `waitsFor` with `kind: completion` requires `WaitForCompletion` instead of `WaitFor`.
- `resource` takes `project`, the project file it has to run (`Bazaar.Api/Bazaar.Api.csproj`), so swapping two projects fails.
- `endpoint` with `port: 0` requires a port Aspire picks, not a fixed one.
- `volume` requires a named, writable volume.
- `http` takes `method`, a JSON `body`, `json` (JSON Pointer to expected value, like `"/0/price": "12.5"`), `headers` (name to a substring of its value, or `""` to only require the header), `contains`, `notContains`, `maxSeconds` (the whole response has to arrive in time, for timeout budgets) and `within` (seconds to keep retrying, for work that finishes in the background). JSON values compare as JSON, so `[5, 1]` matches `[5,1]`; a JSON string matches the expected text exactly. The app starts once and runtime checks run in file order, so a `POST` can change state that the next `GET` checks. Runtime checks cost the learner about 20 seconds, so only add them when they grade behavior a model check can't.
- `tests` takes `mutants`: folder names under the challenge's `mutants/`. Each folder is copied over a copy of the learner's workspace to put a bug in the app, and at least one of the learner's tests has to fail on it. Put a one-line description of the bug in `mutant.txt` in the folder; the learner sees it if their tests miss it.
- Routes that only the checks use (say, one that changes a price so an `http` check can tell whether the cache served stale data) go in `Bazaar.Api/AcademyFixtures.cs`, which the app calls through `app.MapAcademyFixtures()`. Learners don't edit it, and `aspire-academy start` always replaces it, so ship your version in the challenge's `starter/`. Don't put a `starter/` file over anything the learner edits: when a workspace switches challenges, a provided file only replaces the learner's copy if they haven't changed it.
- `wrongFails` in `challenge.yaml` maps a `wrong/` folder to exactly the check ids it fails. Every other check has to pass, so `verify` proves each wrong solution fails for the reason it was written for and not because, say, the app didn't start.
- A workspace stays on one track. Starting a challenge in another track creates a sibling folder (`bazaar-<track>`) from that track's `app/`, because tracks 3-8 all branch off where track 2 ends.

A track can have a `quiz.yaml`. Keep quizzes for things a challenge can't check, like why you'd pick one approach over another. Passing is 80%.

Run `dotnet run --project AspireAcademy.Tool -- verify <id>` to grade one challenge's solution and wrong solutions. Set `ASPIRE_ACADEMY_CURRICULUM=$PWD/curriculum` to point a local build of the tool at your edits.

## Deploying

`deploy/deploy.sh` deploys everything and is safe to rerun. It checks the subscription and secrets, sets up Cloudflare (SSL, a rate limit, AI crawler blocking), runs `aspire deploy` for the API and Cosmos DB, checks the API is capped at one replica, puts `api.learnaspire.dev` behind Cloudflare, deploys the site to Static Web Apps, smoke checks both and binds the custom domains. The comments at the top list the secrets it needs.

The Deploy workflow runs the same script after CI passes on `main`, once the `DEPLOY_ENABLED` variable is `true`. To publish the tool, push a `tool-v<version>` tag.

## Style

- It's "Aspire", never ".NET Aspire". Aspire is polyglot, so keep copy language-neutral where you can.
- Lessons are practical: say what you're building, show the change, end with a "Try it" step that runs `aspire-academy check`.
