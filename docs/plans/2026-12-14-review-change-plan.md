# Review and change plan (2026-12-14)

Five reviews of Aspire Academy at `96e8502`: curriculum, features, design, usability, and a full code review. Adam's decisions are recorded below; every must and should item is being implemented, along with a deeper curriculum.

## How this was done

- **Usability run.** I ran everything as a new learner, from scratch on a clean profile:
  - the app under `aspire start --isolated`
  - a fresh browser with screenshots, axe-core 4.14 and a keyboard walk
  - the CLI installed from a local package into an empty home
  - one MCP client, Copilot CLI
  - Screenshots are in [`2026-12-14-review/`](2026-12-14-review/); timings are inline below.
- **Reviewers.** Three OpenAI models at xhigh (gpt-6.2-sol, gpt-6.1-sol, gpt-5.6-sol). Each did a product review (curriculum, features, design and usability) and a separate full code review.
- **Verification.** I merged the six reports and re-checked every must and every code finding against the source.
  - Two findings were overstated, so I downgraded them or reframed them as decisions. See "Checked and changed" at the end.
  - "Found by" says how many of the three models raised each item independently.

Effort: S under 2 hours, M half a day to 2 days, L more.

## The short version

The grader is the best part, and every reviewer said to keep it. Real Redis eviction, accepted-vs-processed messaging, and tests graded against mutants are why someone would use this instead of reading aspire.dev.

The problems are around it:
1. A new learner can't install the tool, because it was never published.
2. The first practical lesson tells you to `check` before it tells you to `start`.
3. Three pieces of gamification are broken or misleading:
   - one achievement can't be earned
   - quiz pages offer a lesson-complete button that fails
   - the leaderboard ranks self-reported results
4. The curriculum teaches wiring before operating. You don't diagnose anything until track 4, and `aspire add`, `update`, `describe`, `logs` and `doctor` never come up.
5. "Polyglot" means a C# course with a JS/Python appendix. The TypeScript AppHost lesson is reading only.
6. Checks take 30-80 seconds, which is slow for an edit-check loop.

The code review found a few real bugs I introduced in the rigor pass, plus security and privacy issues in the API that need fixing before deploy:
- MCP keeps grading the old workspace after a track switch.
- A polling check can pass after its deadline.
- Failed env checks print secret values.
- Negative checks turn evaluator errors into passes.
- A leaderboard refresh race can republish a learner who hid or deleted their account.
- Old tokens keep working on a re-created account.

## Adam's decisions (2026-12-15)

1. **Gamification:** cut streaks, leaderboards and XP levels and tiers; keep skill milestones. The server-side code, the leaderboard refresh job and the UI all go. This resolves the following by removal:
   - M4's unreachable 5,000 XP achievement
   - K5 (the leaderboard race)
   - the leaderboard parts of K13 and S10
   - C3 (leaderboard tabs)
2. **Polyglot:** relabel only (M8). No TypeScript AppHost grading path.
3. **Quizzes:** replaced by inline "predict, then check" prompts in lessons. The quiz pages and API go, which also resolves K15 (quiz `set:html`) and M4's quiz-page button.
4. **Deploy:** grade the generated Compose output, and do one real local `aspire deploy`.
5. **Resequence:** a new operate-and-debug track right after basics.
6. **Also:** implement every must and should item, including all the confirmed code bugs.

On top of these, Adam asked for a deeper, denser curriculum that teaches distributed-systems principles and covers building with AI and building AI apps with Aspire. That work:
- grows the course to 12 tracks (adding operate, resilience, ai and capstone)
- tracks the principles in `curriculum/principles.yaml`
- adds grader checks for faults and telemetry (`invoke`, `trace`, `artifact`, `annotation` and deploy mode)

## Decisions for Adam (as asked)

These change scope, so I didn't fold them into must/should:

1. **Gamification.**
   - **Option A (recommended by 3/3):** remove streaks, the public leaderboards and XP tiers from the main experience. Keep a few milestones tied to real skills ("first diagnosis", "tests catch a mutant", "deployed locally"). Keep optional sync.
   - **Option B:** keep everything but fix it: label rankings "self-reported", add per-account quotas, fix the leaderboard privacy race and drop the unreachable badge.
   - Either way, D1 below is a must.
2. **Polyglot path.**
   - **Option A:** relabel the current course honestly as the C# AppHost path (S), and stop there.
   - **Option B:** also build a graded TypeScript AppHost path for the core tracks (L). The grader only discovers `.csproj` AppHosts today (`AspireAcademy.Tool/Grading/Grader.cs:33-57`), so this means extending discovery and grading.
   - The relabel is a must in both options.
3. **Quizzes.**
   - **Option A:** keep end-of-track quizzes, add them to tracks 5, 6 and 8, and give them their own result panel.
   - **Option B (2/3):** turn the good scenario questions into inline "predict, then check" prompts and drop the scored quiz pages.
4. **Real deployment.** Grade the generated Compose file and do one local `aspire deploy` run in a capstone (L), or rename the track "Prepare deployment artifacts".
5. **Resequence.** Move an "operate and debug" track right after basics (L, touches tracks 1-4). All three models recommended it.

## Product: must

### M1. Publish the tool, and test the published package
- Found by: 3/3
- Problem: The README and get-started page say `dotnet tool install -g AspireAcademy.Tool`, but nothing has ever been published. A new learner's first command fails. Separately, the release workflow pushes after running only the fast tests, and never installs the package it built.
- Evidence:
  - `README.md:16`; `site/src/pages/get-started.astro:27`
  - No `tool-v*` tag exists, and there's no `NUGET_API_KEY` secret.
  - `.github/workflows/release-tool.yml:23-32`
  - In the run, installing from a local nupkg took 0.7s and `list`, `start`, `task`, `hint` and `status` took 0.2-0.4s each, so the tool itself is fast once it's installed.
- Change: Publish 0.1.0. In the release workflow, require green CI on the tagged commit, then install the built `.nupkg` into an empty tool path and smoke test `list`, `start` and the first `check`, plus the MCP initialize step, before pushing. Show "tested with Aspire 17.0.1" on the site.
- Effort: M. **Needs Adam:** a nuget.org API key, added as the `NUGET_API_KEY` repo secret.
- **Resolved by removal:** Adam doesn't want learners to install a .NET tool. The grader now ships as source in the `workspace` branch (`dotnet .academy/academy.cs <command>`), so there's no NuGet package, no `release-tool` workflow and no `NUGET_API_KEY` to add.

### M2. Put start, edit, check in that order on every lesson
- Found by: 3/3
- Problem: Lesson pages render the lesson body first, and the challenge box with `aspire-academy start` comes last. So "Try it" tells you to run `check` and `aspire run` before you've been told to create the workspace. "Meet Bazaar" sends you to setup, which sends you back. The start command is a raw `<pre>` with no copy button. The first hint for the first challenge talks about resource wiring, but the first failure a learner sees is "no AppHost".
- Evidence:
  - [lesson2-challenge-light.png](2026-12-14-review/lesson2-challenge-light.png)
  - `site/src/components/LessonContent.astro:10-11`; `site/src/components/LessonPanel.astro:19-25`
  - `curriculum/tracks/01-basics/lessons/02-add-an-apphost.md:7-25`
  - `curriculum/tracks/01-basics/challenges/01-add-apphost/challenge.yaml:12`
  - In the run, the first check failed in 0.2s with "No AppHost project found"; hint 1 was "Check which project each resource starts..."
- Change:
  - Put a compact panel at the top of practical lessons: the `start` command, the `cd` it prints, the files to change, then `check`. Use Starlight's `<Code>` so it has a copy button.
  - Leave the result and the next step at the bottom.
  - Fold "Meet Bazaar" into the first lab.
  - Let failed checks carry their own targeted fix (missing AppHost, build error, missing resource) ahead of the generic hint ladder.
- Effort: M

### M3. Make reset recoverable, and stop a typo from triggering it
- Found by: 3/3 (product); 1/3 (code, the argument bug)
- Problem:
  - `--reset` deletes everything in the workspace except `.git`, with no confirmation and no backup. The MCP `start_challenge` tool exposes the same reset. The workspace isn't a git repo.
  - `start <id> --reset --dir` with the path missing resets the *current* workspace instead of failing.
  - `start --dir ~/x <id>` takes `~/x` as the challenge id.
- Evidence: `AspireAcademy.Tool/Academy.cs:109-120`; `AspireAcademy.Tool/Workspace/Workspace.cs:163-174`; `AspireAcademy.Tool/Program.cs:47-54`; `AspireAcademy.Tool/Mcp/AcademyTools.cs:16-21`
- Change:
  - Parse arguments strictly: reject unknown flags and a `--dir` with no value.
  - Make reset move the old contents to a `.aspire-academy/backup-<time>` folder and print its path.
  - Remove reset from MCP, or make it require an explicit `confirm: true`.
  - Optionally `git init` the workspace on `start` and commit the starter, which also gives learners a free diff of what they changed.
- Effort: M

### M4. Fix the pages that break: quiz "Mark lesson complete" and the unreachable achievement
- Found by: 3/3
- Problem:
  - Quiz pages render the lesson panel, so a learner who scores 1/5 sees "Mark lesson complete (+20 XP)". The API rejects it, because a quiz isn't a lesson.
  - The "Aspire regular" achievement needs 5,000 XP, but the whole catalog is worth 4,460: 3,650 from challenges, 28 × 20 from lessons and 5 × 50 from quizzes.
- Evidence: [quiz-submitted.png](2026-12-14-review/quiz-submitted.png); `site/src/components/LessonContent.astro:7`; `AspireAcademy.Api/Endpoints/ProgressEndpoints.cs:114-121`; `curriculum/achievements.yaml:106-111`
- Change: Render `LessonPanel` only for real lesson entries. Drop or rescale the XP achievements, and add a test that every achievement can be earned with the current catalog.
- Effort: S

### M5. Fix the accessibility failures axe found
- Found by: 3/3
- Problem:
  - Every page fails `label-content-name-mismatch`, a serious issue, on the search button.
  - The signed-in dashboard has 36 serious `color-contrast` failures, because locked achievements fade the whole card to 0.55 opacity. Locked and earned are told apart only by styling.
- Evidence: axe results in the evidence log; [dashboard-after.png](2026-12-14-review/dashboard-after.png); `site/src/styles/academy.css:161-171`
- Change: Fix the search button's accessible name. Show locked cards at full text contrast, with an icon and an explicit "Locked"/"Earned" label. Add an axe check to the Playwright smoke tests that fails on serious violations.
- Effort: S

### M6. Grade what the challenges actually claim
- Found by: 2/3 (wrong probe), 1/3 each (optional parameters, Compose waits), 3/3 (deploy artifact)
- Problem:
  - **Health probe.** `healthCheck` only checks that *some* health check annotation exists. An AppHost that probes `/alive` instead of `/health` passes.
  - **Optional inputs.** `parameter` never reads `ParameterResource.Required`. The connection-string challenge always supplies `reporting-dsn`, so its "optional" requirement is never tested.
  - **Compose waits.** deploy-compose says "leave the worker's waits in place" but has no `waitsFor` check.
  - **Deploy artifact.** The deploy track awards "Shipped it" without generating or reading the Compose output.
- Evidence:
  - `AspireAcademy.Grader.Runner/Assertions.cs:218-243`
  - `curriculum/tracks/03-config/challenges/04-connection-string/challenge.yaml:9-11,23-25`
  - `curriculum/tracks/07-deploy/challenges/01-compose/challenge.yaml:9-13`
  - `curriculum/tracks/07-deploy/lessons/01-compose.md:22-26`
  - `curriculum/achievements.yaml:58-63`
- Change:
  - Add `path` to `healthCheck`, or prove readiness behaviorally.
  - Add `required: false` to `parameter`, and run one check with `reporting-dsn` blank.
  - Add the missing `waitsFor` checks.
  - Add a wrong solution for each of these.
  - For the deploy track, see decision 4. At minimum, rename the achievement until the artifact is graded.
- Effort: M (L if decision 4 includes a real deploy)

### M7. List prerequisites by track, and fail early when they're missing
- Found by: 3/3
- Problem: Get started lists only the .NET SDK and the Aspire CLI. Track 2 needs a running container runtime, track 5 needs Docker, and track 6 needs Node and Python. Learners find out mid-check. In the run, the local CLI was 17.0.0 against a 17.0.1 course.
- Evidence: `site/src/pages/get-started.astro:16-20`; `curriculum/tracks/06-polyglot/app/README.md:5`; `CONTRIBUTING.md:64-70`, which says "None of these need Docker", but the challenge suite starts Postgres, Redis and RabbitMQ.
- Change: Stage the requirements on the site per track. Before starting the app, `check` probes for a container runtime and a too-old Aspire CLI, and says exactly what's missing; reuse `aspire doctor` rather than writing our own. Fix the CONTRIBUTING line.
- Effort: M

### M8. Say "C# AppHost path" until there's a real alternative
- Found by: 3/3
- Problem: The track list promises JavaScript, Python and TypeScript AppHosts, but every graded exercise uses a C# AppHost. The TypeScript lesson ends with "The challenges still use the C# AppHost".
- Evidence: `curriculum/tracks.yaml:29-33`; `curriculum/tracks/06-polyglot/lessons/03-typescript-apphost.md:23`
- Change: Relabel now, on the home page, track 6 and get-started. The real TypeScript path is decision 2.
- Effort: S

## Product: should

### S1. Teach the operate-and-debug loop early, and the day-two CLI
- Found by: 3/3
- Problem: After basics, learners go straight into Postgres, Redis and RabbitMQ. The first diagnosis is in track 4. No lesson uses `aspire add`, `aspire update` (self vs project), `describe`, `logs`, `wait`, `doctor`, `docs search` or `aspire resource`. Nothing covers a CLI/SDK version mismatch, even though the usability run hit one.
- Evidence: `curriculum/tracks.yaml:4-27`; `curriculum/tracks/01-basics/lessons/02-add-an-apphost.md:21-25`; aspire.dev [troubleshooting](https://aspire.dev/get-started/troubleshooting/), [aspire add](https://aspire.dev/reference/cli/commands/aspire-add/), [aspire update](https://aspire.dev/reference/cli/commands/aspire-update/)
- Change:
  - Pull the existing 502 incident from track 4 into an "Operate it" lab right after basics: find the failing resource and span, read its logs, fix it.
  - Use `aspire add postgres` in track 2 instead of a hand-edited PackageReference.
  - Add one maintenance lab: upgrade a starter pinned to an older Aspire with `aspire update`, telling apart `--self` and the project update.
  - Decision 5 covers the bigger reorder.
- Effort: L

### S2. One "Continue" action, on the site and in the CLI
- Found by: 3/3
- Problem: Home always links to lesson 1. Dashboard track links always go to each track's first lesson. Nothing remembers where you were in the browser. `status` picks the first unfinished challenge in the whole catalog, not the current track.
- Evidence: `site/src/pages/index.astro:19`; `site/src/pages/dashboard.astro:10,92`; `AspireAcademy.Tool/Academy.cs:342-362`
- Change: Store the last lesson in `localStorage` and show "Continue: <lesson>" first on home and the dashboard, signed in or not. Make `status` and `start` prefer the current track. "Already know this? Start here" links on track pages are enough placement; don't build a placement test.
- Effort: M

### S3. Shorten the edit-check loop without weakening the final check
- Found by: 3/3
- Problem: A passing check takes 30-80 seconds on most challenges, about 17 minutes in total, before any retries. Unchanged warm rechecks take 20.5s. Runtime checks start the app even when model checks have already failed. A pending sync blocks the local result for up to 30 seconds.
- Evidence: per-challenge timings below; `AspireAcademy.Grader.Runner/CheckRunner.cs:40-77`; `AspireAcademy.Tool/Academy.cs:196-247`; `AspireAcademy.Tool/Progress/AcademyApi.cs:46-50`
- Change:
  - Skip starting the app when model checks fail, and say so.
  - Print timed phases (build, start, checks, mutants).
  - Print the local result before syncing, and bound the sync to a few seconds.
  - Consider `check --quick` (model only, never records a pass).
  - Measure again with the same script.
- Effort: M

| Track | Passing `check` (s, idle Mac) |
|---|---|
| Basics | 2.2, 16.5, 33.0, 37.9 |
| Integrations | 57.3, 43.0, 9.0, 46.6 |
| Config | 57.8, 39.8, 39.6, 49.8 |
| Observability | 63.8, 43.8, 44.9 |
| Testing | 81.4, 82.3, 77.7 |
| Polyglot | 30.4, 39.8 |
| Deploy | 4.5, 3.2, 3.1 |
| Extending | 32.5, 34.2, 54.6 |

### S4. Stop handing out the answer before the task
- Found by: 2/3
- Problem: "Add an AppHost" shows the complete AppHost before the exercise, and the hints then repeat it. Several later lessons do the same.
- Evidence: `curriculum/tracks/01-basics/lessons/02-add-an-apphost.md:9-19`; `curriculum/tracks/01-basics/challenges/01-add-apphost/challenge.yaml:12-14`
- Change: Give the acceptance criteria first, plus a smaller worked example of a *different* resource. Order hints as concept, then location, then API, then code.
- Effort: M

### S5. Cut the remaining repetition
- Found by: 3/3
- Problem: Three things are taught more than once:
  - Optional-dependency handling (timeout, JSON, generic 503) is taught three times.
  - The store-name parameter override is done again in testing.
  - HTTP dashboard commands are implemented twice.
- Evidence:
  - `curriculum/tracks/03-config/lessons/02-external-service.md`, `curriculum/tracks/03-config/lessons/04-connection-string.md`, `curriculum/tracks/06-polyglot/lessons/02-python-service.md:13-17`
  - `curriculum/tracks/01-basics/lessons/05-parameters.md:7-23` vs `curriculum/tracks/05-testing/lessons/03-config-in-tests.md:7-23`
  - `curriculum/tracks/04-observability/lessons/03-dashboard-commands.md` vs `curriculum/tracks/08-extending/lessons/02-commands-and-events.md`
- Change: Teach optional dependencies once, and ship that boilerplate in later starters. Merge testing labs 2 and 3 into one capstone that keeps the mutants. Make the track 4 command an operator action, and keep command authoring in track 8.
- Effort: M

### S6. Environments, production config, and cloud electives
- Found by: 3/3
- Problem: No lab runs the same app against two environments. Nothing covers `aspire secret set --environment`, externally owned production dependencies, Azure integrations (with the emulators) or Kubernetes output.
- Evidence: `curriculum/tracks/03-config/lessons/03-secrets.md:7-17`; `curriculum/tracks/07-deploy/lessons/02-parameters-in-prod.md:7-24`; aspire.dev [Azure](https://aspire.dev/deployment/azure/), [Kubernetes](https://aspire.dev/deployment/kubernetes/)
- Change: Add one core lab with Development vs a named environment. Add optional electives: Azure resources run as local emulators, and generating and inspecting Kubernetes/Helm output. Neither should need a subscription or cluster.
- Effort: L

### S7. Teach Aspire's own agent tooling, separately from the Academy tutor
- Found by: 3/3
- Problem: Learners set up `aspire-academy mcp` (task, hints, grading) but never use Aspire's MCP server or skills (`aspire agent init`) to look at live resources, logs and traces. Those are different tools, and a learner should leave knowing which to reach for.
- Evidence: `AspireAcademy.Tool/Mcp/AcademyTools.cs:13-49`; aspire.dev [AI coding agents](https://aspire.dev/get-started/ai-coding-agents/), [Aspire MCP server](https://aspire.dev/get-started/aspire-mcp-server/)
- Change: Reuse the 502 incident. Find the failing span from the dashboard, the CLI, or an agent using Aspire MCP. The grader checks the fix; an agent isn't required to pass.
- Effort: M

### S8. Explain the track branch model
- Found by: 3/3
- Problem: The README says every track builds on the same app, but tracks 3-8 start from track 2's end in sibling folders. The CLI prints the new folder, but the site never explains it, so switching from track 4 to track 5 looks like lost work.
- Evidence: `curriculum/tracks.yaml:1-3`; `README.md:11-16`; `AspireAcademy.Tool/Academy.cs:59-70`
- Change: Show a small track map on home and track pages: basics → integrations → electives. Before a cross-track switch, say what carries over and print the exact `cd`. Fix the README wording.
- Effort: S

### S9. Navigation: show the current track, not the whole curriculum
- Found by: 3/3
- Problem: The sidebar expands every lesson in all 8 tracks. That's 30+ tab stops before the content, and a long mobile menu. Dashboard, Leaderboard and Get the tool sit above the lessons and show up in previous/next pagination.
- Evidence: `site/astro.config.mjs:25-42`; the keyboard walk in the evidence log; [mobile-menu.png](2026-12-14-review/mobile-menu.png)
- Change: Expand only the active track. Move the account pages to the header. Build previous/next from curriculum order only. Add a "Basics · 2 of 5" breadcrumb. Keep the skip link, focus styles and search, which already work.
- Effort: M

### S10. Rebuild the dashboard around the next step
- Found by: 3/3
- Problem: The dashboard leads with four stat cards and a 20-badge grid, mostly locked. There's no next action. Other problems:
  - The delete button wraps inside its pill.
  - A failed privacy save silently reverts, and delete has no failure state.
  - An API outage shows you as signed out, because every profile error becomes `null`.
- Evidence: [dashboard-after.png](2026-12-14-review/dashboard-after.png); `site/src/pages/dashboard.astro:24-55,105-118`; `site/src/lib/api.ts:81-84`
- Change: Order the page as Continue card, then current track progress, then sync state, then collapsed milestones. Put account settings in their own section with pending, success and error states. Distinguish signed out, expired and API unavailable.
- Effort: M (depends on decision 1)

### S11. Home page: lead with the outcome and the setup
- Found by: 3/3
- Problem: The hero heading is smaller than "How it works", and four generic cards (including "Earn XP") push the tracks down. On mobile the first track is below all four. The primary CTA skips setup.
- Evidence: [home-light.png](2026-12-14-review/home-light.png) vs [aspiredev-home.png](2026-12-14-review/aspiredev-home.png); [mobile-home.png](2026-12-14-review/mobile-home.png); `site/src/styles/aspire.css:361-379`; `site/src/pages/index.astro:10-47`
- Change: Use one clear H1 about the outcome ("Run and debug a real Aspire app"), a "tested with Aspire 17.0.1" pill, and "Set up" as the primary CTA ("Continue" for returning learners). Replace the four cards with one start → edit → check line, and show a real dashboard screenshot of Bazaar. Borrow aspire.dev's hierarchy, not its branding.
- Effort: M

### S12. Clear sign-in states, on the web and in the CLI
- Found by: 3/3
- Problem:
  - With no OAuth configured, `login` prints the raw 503 problem JSON.
  - Declining on GitHub's consent page leaves the browser on the API's JSON error instead of returning to the site.
  - In dev, the site always uses a `window.prompt` dev login, even when OAuth is configured, so the real web flow can't be tried locally.
  - In my run, "Sign in" looked like it did nothing. That was the prompt being auto-dismissed by Playwright, not a dead button.
- Evidence: `AspireAcademy.Tool/Progress/AcademyApi.cs:132-142`; `AspireAcademy.Api/Auth/AuthEndpoints.cs:26-36`; `site/src/lib/api.ts:39-55`
- Change:
  - Map auth errors to short messages that say local learning still works.
  - Redirect an OAuth denial back to `/signin/#error=`.
  - Use dev login only when OAuth isn't configured.
- Effort: M

### S13. MCP setup: a read-only first prompt, and the Windows lookup
- Found by: 2/3
- Problem: The suggested first prompt starts a workspace. Learners should first confirm the client sees the right folder. Claude Code and Cursor are still untested (neither is installed here). There's no PowerShell lookup for the executable path. In the run, the MCP flow took 47.6s and 0.52 credits for task, hint and check, and worked first time.
- Evidence: `site/src/pages/get-started.astro:49-76`; `README.md:34-70`
- Change: Make the first prompt "Tell me which folder and challenge you see. Don't edit or run a check." Add `(Get-Command aspire-academy).Source`. Say that the learner's client spends its own credits.
- Effort: S

## Product: could

- **C1.** A 404 page with Continue and track links. S.
- **C2.** Hide `verify` from learner help (show it only in CONTRIBUTING). S.
- **C3.** The leaderboard uses `role="tab"` without arrow-key handling or tab panels. Use `aria-pressed` buttons instead. S.
- **C4.** Add an Aspire Academy mark. Keep the community label. S.

## Code review

All findings below were re-checked against the code. "Found by" counts the three code reviewers.

### Code: must

| # | Finding | Found by | Evidence | Change | Effort |
|---|---|---|---|---|---|
| K1 | MCP keeps grading the old workspace after `start_challenge` switches tracks. `Workspace` prefers the launch directory over the new sibling folder. | 1/3, confirmed | `AspireAcademy.Tool/Academy.cs:20-22,84-91` | Track the active workspace on the `Academy` instance after a start or switch. Add a protocol test launched inside the first workspace. | M |
| K2 | Failed env and HTTP checks print the real value or body. The secrets challenge uses `Payments__ApiKey`, and the output goes to the AI client over MCP. | 3/3 | `AspireAcademy.Grader.Runner/Assertions.cs:209,213`; `CheckRunner.cs:123` | Don't print env values or response bodies. Say which assertion failed. Test with a sentinel secret. | S |
| K3 | A polling check can pass after its deadline. With less than 1s left, the next request gets a fresh 30s timeout, and a late success counts. Messaging's `within: 12` is affected. I introduced this in the rigor pass. | 2/3 | `AspireAcademy.Grader.Runner/CheckRunner.cs:229-250` | Use an absolute deadline. Cap each request at the remaining time, and don't start a request after the deadline. | S |
| K4 | A negative check passes when its positive evaluation throws, or when the check type is unknown. | 1/3, confirmed | `AspireAcademy.Grader.Runner/Assertions.cs:32-35,51-57` | Return present, absent or error separately. Reject unknown types before evaluating. | S |
| K5 | The leaderboard refresh race: a refresh that read a user before they hid or deleted their account can save after the explicit refresh and republish them. The save is an unconditional upsert. | 3/3 | `AspireAcademy.Api/Gamification/Leaderboards.cs:30-47`; `AspireAcademy.Api/Data/AcademyStore.cs:108-109`; `ProgressEndpoints.cs:86-111` | Filter hidden and deleted users when serving the board, not only when computing it. Serialize refreshes. Add a test that pauses a refresh across an opt-out. | M |
| K6 | Deleting an account doesn't revoke tokens. User IDs come from the GitHub ID, so a 30-day token issued before deletion works on the re-created account. | 1/3, confirmed | `AspireAcademy.Api/Auth/TokenService.cs:12-28`; `AuthEndpoints.cs:81-89` | Add an account generation (or session id) claim, and check it on authenticated requests. | M |
| K7 | Offline passes are synced as passing every check in the *current* catalog, even ones added after the pass. That defeats the server's version-drift check. | 1/3, confirmed | `AspireAcademy.Tool/Academy.cs:228`; `LocalProgress.cs:95-102` | Store the passed check ids and the catalog revision with the pass, and submit those. | M |
| K8 | A corrupt `progress.json` is silently replaced with an empty one on the next write. | 1/3, confirmed | `AspireAcademy.Tool/Progress/LocalProgress.cs:24-47` | Move the bad file aside, print where it went, and write atomically (temp file and rename). | S |

### Code: should

| # | Finding | Found by | Evidence | Change | Effort |
|---|---|---|---|---|---|
| K9 | The deploy workflow runs mutable code in a job with production secrets: actions on tags, `curl … \| bash` for the Aspire CLI, and an unpinned `npx @azure/static-web-apps-cli`. | 3/3 | `.github/workflows/deploy.yml:53-88`; `deploy/deploy.sh:295-302` | Pin actions to SHAs, pin the CLI version and verify its checksum, lock the SWA CLI in `package-lock`, and scope secrets to the steps that use them. Do this before phase 5. | M |
| K10 | Each deploy briefly drops the API's ingress restriction, because `aspire deploy` replaces it and the script re-applies it afterwards. The API meanwhile trusts `CF-Connecting-IP` for rate limiting. | 2/3 | `deploy/deploy.sh:180-228`; `AspireAcademy.Api/Program.cs:65-75,123-128` | Set the restriction in the deployed infrastructure (`PublishAsAzureContainerApp`), and trust forwarded headers only from Cloudflare. | M |
| K11 | Sync: one rejected item (say, a retired challenge returning 404) stops the whole batch. A slow sync can also finish after a logout or login and mark the new account's progress synced. | 3/3 | `AspireAcademy.Tool/Academy.cs:225-252`; `AcademyApi.cs:140-143` | Handle errors per item. Key sync state by account. | S |
| K12 | Cancellation is reported as "timed out". The process tree is killed without waiting, and the output buffer is read while the pumps still write to it. | 3/3 | `AspireAcademy.Tool/Grading/Grader.cs:314-351` | Separate cancellation from timeout. Await exit and the pumps with a bounded grace period. Keep a bounded output tail. | M |
| K13 | Result submission is capped at 100 items, but `toolVersion` and the id lengths are unbounded and stored on the user document. Settings changes and deletes always recompute both boards. | 3/3 | `AspireAcademy.Api/Endpoints/ProgressEndpoints.cs:102-145,194-197`; `Leaderboards.cs:14-27` | Cap the body and field sizes. Skip no-op writes. Coalesce refreshes. | S |
| K14 | A mutant counts as caught if *any* test fails, including a fixture that fails to start in the copy. | 1/3, confirmed | `AspireAcademy.Tool/Grading/TestCheck.cs:39-62` | Run the unmutated copy too, and require the mutant run to fail with no startup errors. | M |
| K15 | Quiz text is rendered with `set:html`. The curriculum is trusted repo content, but it sits next to a 30-day token in `localStorage`, and there's no CSP. | 2/3 | `site/src/pages/tracks/[track]/quiz.astro:22,27`; `site/src/lib/api.ts:32-33`; `site/public/staticwebapp.config.json` | Render the text as escaped text with inline code. Add a CSP. | S |
| K16 | Runtime checks strip named volumes but leave writable bind mounts, so a learner's bind-mounted data directory gets real writes during a check. | 1/3, confirmed | `AspireAcademy.Grader.Runner/CheckRunner.cs:82-98` | Replace writable bind mounts with scratch directories during grading. | S |
| K17 | AppHost discovery walks `.venv` and `venv`, which track 6 tells learners to create. | 1/3, confirmed | `AspireAcademy.Tool/Grading/Grader.cs:31` | Add `.venv`, `venv`, `__pycache__` and `.aspire` to `Skipped`. | S |
| K18 | The "file the learner didn't change" comparison is exact text, so a CRLF checkout on Windows makes shipped files look edited. CI is Linux only. | 1/3, confirmed | `AspireAcademy.Tool/Workspace/Workspace.cs:137-148`; `.github/workflows/ci.yml` | Normalize line endings when comparing. Add a Windows job for the unit tests. | S |
| K19 | The drift workflow opens a "challenges no longer pass" issue on any failure, including setup and network failures. | 1/3, confirmed | `.github/workflows/drift.yml:58-77` | Gate it on the verify step's outcome and a non-empty log. | S |
| K20 | `verify`, mutant copies and generated check projects are left in the temp folder. | 1/3 | `AspireAcademy.Tool/Grading/Verifier.cs:23-49`; `Grader.cs:200-214` | Delete in `finally`. Version and expire the check-project cache. | S |
| K21 | No top-level error boundary: a malformed `.aspire-academy.json` or an unknown `verify` id prints a stack trace. | 1/3 | `AspireAcademy.Tool/Program.cs:35-39,128-132`; `Workspace.cs:19-27` | Catch expected errors and print one line, with the details behind `--verbose`. | S |
| K22 | Grading builds and runs the workspace's code as the current user, and MCP can fall back to the last workspace without saying so. That's inherent to local grading, but it should be explicit. | 1/3 | `AspireAcademy.Tool/Grading/Grader.cs:297-314`; `Academy.cs:20-22` | Print the resolved workspace before every check. Document that `check` runs your code. Pass a minimal environment. | S |

### Code: could

- **K23.** Untrack `.playwright-cli/`: 7 snapshots from the old React UI that `.gitignore` already ignores. S.
- **K24.** `curriculum/legacy` (179 files, 915 KB) is excluded from every build. Move it to a tag or delete it if it's no longer used as source material. S.
- **K25.** Remove the stale repo secrets `OPENAI_CONNECTION_STRING` (the AI tutor is gone) and `ACA_CERT_NAME`. S.
- **K26.** The API maps `/health` only in Development (`AspireAcademy.ServiceDefaults/Extensions.cs:109-123`). In production nothing probes it, so it doesn't break deploys. Add `WithHttpProbe` and a minimal production `/alive` if we want ACA health. S.
- **K27.** Materialization doesn't refuse symlinks or check that paths stay inside the workspace. The curriculum is bundled and trusted, so the risk is low; it's mostly a guard for a learner's own symlinked folders. S.

## Checked and changed

- **Production health probe "fails rollout"** (1 reviewer, must): overstated. `WithHttpHealthCheck` doesn't create Container Apps probes in 17.0.1; probes come from `WithHttpProbe`. Moved to K26 as could.
- **"Sign in does nothing"** (my evidence): wrong diagnosis. It's the dev-mode `window.prompt`, which Playwright dismissed. The real issues are in S12.
- **Leaderboard forgery** (2 reviewers): true. Results are self-reported by design, and the spec accepted that because only XP is at stake. Whether that's still acceptable on a public board is decision 1, not a bug.
- **Placement test** (1 reviewer, should): the other two said not to build one. S2 covers skipping ahead with links instead.

## Usability timings (new learner, clean profile)

| Step | Time |
|---|---|
| `aspire start` (Cosmos emulator image already pulled) until api and site healthy | 25.0s |
| Home page first load (dev server) / other pages | 1.36s / ~0.55s |
| Install the tool from a local nupkg | 0.7s |
| `start`, `task`, `hint`, `status` | 0.2s each |
| `aspire init` in the workspace | 4.9s |
| `check`, no AppHost yet | 0.2s |
| `check`, empty AppHost | 2.3s |
| `check`, solved first challenge | 1.6s |
| `check`, unsolved service-defaults (starts the app) | 5.5s |
| Mark lesson complete | 0.24s |
| MCP in Copilot CLI: task, hint and check | 47.6s, 0.52 credits |
| aspire.dev home, for comparison | 2.4s |

## Suggested order

1. **First lap works** (all musts except M6's deploy part, plus K1-K8): M1, M2, M3, M4, M5, M7, M8, the grading fixes in M6, K1-K8. A stranger can install the published tool, finish Basics without an account, and switch to Integrations without losing work.
2. **Coming back works**: S2, S3, S8, S9, S10, S11, S12, S13, then K9-K22 before deploy.
3. **Curriculum**: decisions 2-5, then S1, S4, S5, S6, S7.
