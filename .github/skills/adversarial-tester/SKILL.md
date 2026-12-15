---
name: adversarial-tester
description: "Runs adversarial testing against a local Aspire Academy (aspire run) to find bugs and broken flows. USE FOR: deliberately breaking sign-in, progress, quiz and result submission, XP and leaderboards, CORS, rate limits, and the grader CLI (`dotnet .academy/academy.cs`). DO NOT USE FOR: writing features (use add-feature) or routine smoke tests (use add-e2e-tests)."
---

# Adversarial testing

Start the app with `aspire run`. Locally the API allows dev login (`POST /auth/dev {"login":"..."}`), which returns a token.

## Things to try

API (use curl with `Authorization: Bearer <token>`):
- Submit challenge results for a challenge that doesn't exist, with extra checks, with no checks, or with all checks failing. XP should only come from a real pass, once.
- Complete the same lesson twice, or in parallel. XP should be awarded once.
- Submit a quiz with the wrong number of answers, out-of-range answers, or repeat a passed quiz.
- Use an expired, malformed or unsigned token. Expect 401, not 500.
- Call `/auth/github/start` with a `returnTo` on another origin. Expect 400.
- Send a CORS preflight from an origin that isn't the site. It shouldn't be allowed.
- Hammer `/auth/*` and check you get 429s.

Site (Playwright or a browser):
- Sign out mid-flow, refresh on every page, double-click "Mark complete".
- Check lesson and quiz pages never ship quiz answers.

CLI:
- `dotnet .academy/academy.cs check` outside a workspace, with a broken AppHost, offline, and signed out. Each should fail with a clear message.

Write a failing test for each real bug you find (`AspireAcademy.Api.Tests`, `AspireAcademy.Tool.Tests` or `site/tests`), then fix it.
