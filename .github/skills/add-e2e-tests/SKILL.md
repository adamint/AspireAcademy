---
name: add-e2e-tests
description: "Adds Playwright smoke tests for the Astro site in site/tests. USE FOR: browser tests of sign-in, lessons, completions, quizzes, dashboard and leaderboard. DO NOT USE FOR: API or tool unit tests (use add-feature)."
---

# Add site browser tests

The site's Playwright tests live in `site/tests/smoke.spec.ts`. They run against the static build with the API mocked, so they're fast and don't need Docker or Cosmos DB.

## How they work

- `playwright.config.ts` builds the site with `PUBLIC_API_URL=http://api.test` and serves `dist/`.
- Tests mock API calls with `page.route('http://api.test/**', ...)`. Return the same shapes the API returns (see `src/lib/api.ts`).
- Sign-in is a token in localStorage. Set it with `page.addInitScript` to test signed-in pages.

## Adding a test

1. Add a `test(...)` to `site/tests/smoke.spec.ts`. Keep it to a real user flow: open a page, do the thing, check what the user sees.
2. Run `cd site && npx playwright test`.
3. If the test needs a new API response shape, update `src/lib/api.ts` types first.

Keep the suite small. A few tests that cover sign-in, a lesson, a completion and the leaderboard catch most breakage. API behavior belongs in `AspireAcademy.Api.Tests`.
