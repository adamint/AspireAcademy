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

To point the grader at your local API:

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
AspireAcademy.Tool/             The grader: CLI and MCP server, shipped as source in the workspace branch
AspireAcademy.Grader.Runner/    Grader code compiled into the learner's check project
AspireAcademy.Api/              Minimal API: auth, progress, milestones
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

The grader, the API and the site all read `curriculum/`. The workspace branch carries it next to the grader, the API copies the YAML and Markdown into its output, and the site builds lessons into static pages.

## Tests

```bash
dotnet test AspireAcademy.Api.Tests
dotnet test AspireAcademy.Tool.Tests --filter 'Category!=Challenges'   # fast
dotnet test AspireAcademy.Tool.Tests --filter 'Category=Challenges'    # grades every solution, a few minutes
```

The API tests swap Cosmos DB for an in-memory store. Challenge verification starts real dependencies such as Redis and RabbitMQ; start Docker or Podman first. Compose deploy checks need Docker.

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

Model checks: `resource`, `reference`, `waitsFor`, `endpoint`, `env`, `healthCheck`, `parameter`, `annotation`, `volume`, `command`. Runtime checks: `healthy`, `http`, `invoke`, `trace`, `log`. `tests` runs `dotnet test` in the workspace. Set `mode: publish` to inspect the publish model and, with `artifact` checks, the generated files. Use `mode: deploy` to run a local Docker Compose deployment and grade the deployed services with `http`.

Deploy grading builds and deploys against the same Docker daemon. It uses per-run image names so an older local image can't mask a failed build or be deployed by mistake.

Grade behavior, not the look of the wiring. A check list that a plausible wrong answer passes isn't done. What's available:

- `present: false` on a model check means the thing must not exist (a dev-only resource in publish mode, a wait that shouldn't be there). The resource that owns it still has to exist. A negative `waitsFor` without `kind` rules out every kind of wait.
- `waitsFor` with `kind: completion` requires `WaitForCompletion` instead of `WaitFor`.
- `resource` takes `project`, the project file it has to run (`Bazaar.Api/Bazaar.Api.csproj`), so swapping two projects fails.
- `endpoint` with `port: 0` requires a port Aspire picks, not a fixed one.
- `healthCheck` with `path: /health` requires an HTTP probe for exactly `/health`, not just any health check.
- `parameter` takes `required: false` to verify the app can leave the parameter unset. `required: true` rules out an optional parameter. Omit it if you only care that the parameter exists or is secret.
- `annotation` takes `resource` and the annotation type name (`annotation: ExcludeFromMcpAnnotation`). Use `present: false` to rule the annotation out.
- `volume` requires a named, writable volume.
- `http` takes `method`, a JSON `body`, `requestHeaders` (name to value), `json` (JSON Pointer to expected value, like `"/0/price": "12.5"`), `headers` (name to a substring of its response value, or `""` to require only the header), `contains`, `notContains`, `maxSeconds` (deadline for the entire response) and `within` (seconds to wait). Polling retries only safe methods unless you set `retryUnsafe: true`. Use that only when repeating the request won't create unwanted side effects. Responses are capped at 2 MiB. Runtime checks run in file order, so a `POST` can change state for the next `GET`.
- `invoke` takes `resource` and `command`, either a custom command or `resource-stop`, `resource-start`, or `resource-restart`. Start and restart also wait for readiness. Set `within` to cap the command and its readiness wait (default 30 seconds).
- `trace` observes spans exported during the run. Use `resource` to restrict the span to one service and `span` to match a substring of its name. `attributes` checks span and resource attributes by key and value (`""` means the key exists). `resources: [web, api, worker]` requires one trace containing spans from all three, not unrelated spans from each service. Trigger traffic with an earlier `http` check; `within` caps how long to wait for spans (default 10 seconds).
- `trace` also accepts `count` for the exact number of matching spans and `absentAttributes` for keys the matching spans must not carry. These checks observe the full `within` window so a late span can't invalidate an early pass.
- `log` takes `resource` and `contains` (a substring of the exported log body). Use `inTraceWith: [api, worker]` to require the log's trace to contain spans from those services. Failure messages show only resource and event names, not log bodies.
- `artifact` takes a `path` relative to the publish output, like `docker-compose.yaml`. Use `contains` or `notContains` for text and `yaml` for comparisons by JSON Pointer (same rules as `http`'s `json`). `present: false` requires that the file doesn't exist, or, if `yaml` is set, that none of the listed pointers exists in the file.
- In `mode: deploy`, the grader builds and deploys a separate Compose project and tears it down afterward. An `http` check uses `resource` and (optionally) `endpoint` to find the service's published host port; a port published only on the Compose network isn't enough.
- `tests` takes `mutants`: folder names under the challenge's `mutants/`. Each folder overlays a copy of the learner's workspace to put a bug in the app. Tests must pass in an unmodified copy and fail inside the test body on each mutant; a busted fixture doesn't count. Put a one-line description in `mutant.txt`; the learner sees it if their tests miss the bug.
- Routes that only the checks use (say, one that changes a price so an `http` check can tell whether the cache served stale data) go in `Bazaar.Api/AcademyFixtures.cs`, which the app calls through `app.MapAcademyFixtures()`. `start` refreshes shipped fixture files there and in the `Bazaar.Supplier` and `Bazaar.FakeModel` projects. Don't put an ordinary `starter/` file over anything the learner edits: when a workspace switches challenges, a provided file only replaces the learner's copy if they haven't changed it.
- `wrongFails` in `challenge.yaml` maps a `wrong/` folder to exactly the check IDs it fails. Both `check` and `verify` skip runtime checks after a failed model check. Don't list skipped checks in `wrongFails`; use a separate wrong variant if you want to exercise runtime behavior.
- Starting a challenge in another track creates that track's folder (`<workspace>/<track>/`, like `basics/`) from its `app/`.

### Maintainer grading commands

`check` builds and runs the track's code as your user, including in MCP. Check only code you trust. Use `check --quick` for model checks without recording a pass.

From the repo, run `dotnet run --project AspireAcademy.Tool -- verify <id>` to grade one challenge's solution and wrong solutions. Set `ASPIRE_ACADEMY_CURRICULUM=$PWD/curriculum` to point a local build at your edits.

## The workspace branch

Learners clone the `workspace` branch, not `main`. `deploy/build-workspace.sh` generates it from `main`: the grader source in `.academy/`, the curriculum and the MCP configs for VS Code and Claude Code. `.github/workflows/workspace.yml` publishes it after CI passes on `main`. Don't edit the branch by hand.

## Deploying

`deploy/deploy.sh` deploys everything and is safe to rerun. It checks the subscription and secrets, sets up Cloudflare (SSL, a rate limit, AI crawler blocking), runs `aspire deploy` for the API and Cosmos DB, checks the API is capped at one replica, puts `api.learnaspire.dev` behind Cloudflare, deploys the site to Static Web Apps, smoke checks both and binds the custom domains. The comments at the top list the secrets it needs.

The Deploy workflow runs the same script after CI passes on `main`, once the `DEPLOY_ENABLED` variable is `true`.

## Style

- It's "Aspire", never ".NET Aspire". Aspire is polyglot, so keep copy language-neutral where you can.
- Lessons are practical: say what you're building, show the change, end with a "Try it" step that runs `dotnet .academy/academy.cs check`.
