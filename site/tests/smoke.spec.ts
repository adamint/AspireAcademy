import AxeBuilder from '@axe-core/playwright';
import { expect, test as base, type Page } from '@playwright/test';

const test = base.extend<{ checkCsp: void }>({
  checkCsp: [async ({ page }, use) => {
    const violations: string[] = [];
    page.on('console', (message) => {
      if (/content.security.policy/i.test(message.text())) violations.push(message.text());
    });
    await use();
    expect(violations).toEqual([]);
  }, { auto: true }],
});

const lesson = '/tracks/basics/02-add-an-apphost/';
const profile = {
  login: 'ada',
  name: 'Ada',
  avatarUrl: null,
  xp: 120,
  lessons: ['basics/03-service-defaults'],
  challenges: ['basics-add-apphost'],
  achievements: { 'first-lesson': '2026-12-09T10:00:00Z' },
};
const milestones = [
  { id: 'first-lesson', title: 'First steps', description: 'Finish your first lesson.', icon: '👣', type: 'lessons', count: 1 },
  { id: 'five-challenges', title: 'Getting the hang of it', description: 'Pass five challenges.', icon: '🧩', type: 'challenges', count: 5 },
];

async function signIn(page: Page) {
  await page.addInitScript(() => localStorage.setItem('aspire-academy-token', 'test-token'));
  await page.route('http://api.test/api/me', (route) => route.fulfill({ json: profile }));
  await page.route('http://api.test/api/achievements', (route) => route.fulfill({ json: milestones }));
}

test('home leads with setup and shows all tracks', async ({ page }) => {
  const response = await page.goto('/');
  expect(response?.headers()['content-security-policy']).toMatch(/script-src 'self'[^;]+sha256-/);
  expect(response?.headers()['content-security-policy']).toContain('http://api.test');
  await expect(page.getByRole('heading', { level: 1, name: 'Run and debug a real Aspire app' })).toBeVisible();
  await expect(page.getByText('Community project', { exact: true })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Set up', exact: true })).toHaveAttribute('href', '/get-started/');
  await expect(page.locator('.map-card')).toHaveCount(12);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  const search = page.getByRole('dialog', { name: 'Search' });
  await expect(search).toBeVisible();
  await search.getByRole('textbox', { name: 'Search' }).fill('JS and Python services');
  await expect(search.getByRole('link', { name: 'JS and Python services (C# AppHost)', exact: true })
    .and(search.locator('[href="/tracks/polyglot/"]'))).toBeVisible();
  await page.keyboard.press('Escape');
  await page.getByRole('link', { name: 'Add Aspire to an existing app', exact: true }).click();
  await page.getByRole('link', { name: 'Add an AppHost', exact: true }).last().click();
  await expect(page).toHaveURL(lesson);
  await expect(page.locator('.academy-sidebar details[open]')).toHaveCount(1);
  await expect(page.getByRole('navigation', { name: 'Lesson position' })).toContainText('Basics');
});

test('a learner can open a prediction and resume this lesson without signing in', async ({ page }) => {
  await page.goto(lesson);
  await expect(page.getByRole('heading', { name: 'Your challenge' })).toBeVisible();
  await expect(page.locator('.try-it pre').first()).toContainText('dotnet .academy/academy.cs start basics-add-apphost');
  await expect(page.locator('.try-it pre').nth(1)).toContainText('aspire init --language csharp');
  await expect(page.locator('.try-it pre').last()).toContainText('dotnet ../.academy/academy.cs check');
  await expect(page.locator('.try-it .copy button')).toHaveCount(3);
  await expect(page.getByRole('link', { name: 'Sign in with GitHub to sync your progress' })).toBeVisible();
  const prompt = page.locator('.predict').first();
  const summary = prompt.locator('summary');
  await expect(summary).toHaveText('Check your answer');
  await expect(prompt.locator('details')).not.toHaveAttribute('open');
  await summary.focus();
  await page.keyboard.press('Enter');
  await expect(prompt.locator('details')).toHaveAttribute('open');
  await expect(prompt.locator('details p').first()).toBeVisible();

  for (const path of ['/', '/dashboard/', '/404.html']) {
    await page.goto(path);
    await expect(page.getByRole('link', { name: 'Continue: Add an AppHost' })).toHaveAttribute('href', lesson);
  }
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();
});

test('a principle tag links to the challenges that grade it', async ({ page }) => {
  const serviceDefaults = '/tracks/basics/03-service-defaults/';
  await page.goto(serviceDefaults);
  await page.locator('.principle-tags').getByRole('link', { name: 'Alive, healthy and ready are different questions' }).click();
  await expect(page).toHaveURL('/principles/#health-vs-readiness');
  await expect(page.locator('section', { has: page.locator('#health-vs-readiness') }).getByRole('link', { name: 'Add ServiceDefaults and health checks' }))
    .toHaveAttribute('href', serviceDefaults);
});

test('signed-in learner can complete a lesson and see the dashboard', async ({ page }) => {
  await signIn(page);
  let synced = profile;
  await page.route('http://api.test/api/me', (route) => route.fulfill({ json: synced }));
  await page.route('http://api.test/api/me/lessons/basics/02-add-an-apphost/complete', (route) => {
    expect(route.request().method()).toBe('POST');
    synced = { ...profile, xp: 140, lessons: [...profile.lessons, 'basics/02-add-an-apphost'] };
    return route.fulfill({ json: { xp: 20, newAchievements: [], alreadyDone: false, profile: synced } });
  });
  await page.goto('/');
  await expect(page.getByRole('link', { name: 'Continue: Add an AppHost' })).toHaveAttribute('href', lesson);
  await page.goto(lesson);
  await expect(page.getByText('You passed this challenge.')).toBeVisible();
  await page.getByRole('button', { name: 'Mark lesson complete (+20 XP)' }).click();
  await expect(page.locator('[data-complete-status]')).toHaveText('Lesson complete. +20 XP.');
  await page.getByRole('banner').getByRole('link', { name: 'Dashboard', exact: true }).click();
  const defaults = '/tracks/basics/03-service-defaults/';
  await expect(page.getByRole('link', { name: 'Continue: ServiceDefaults and health checks' })).toHaveAttribute('href', defaults);
  await expect(page.locator('[data-track-progress]')).toContainText('2 of');
  await expect(page.locator('[data-sync-state]')).toContainText('Showing synced progress for ada');
  await expect(page.locator('[data-milestones]')).not.toHaveAttribute('open');
  await page.getByText('Skill milestones', { exact: true }).click();
  await expect(page.getByText('Earned', { exact: true })).toBeVisible();
  await expect(page.getByText('Locked', { exact: true })).toBeVisible();
  await page.goto('/');
  await expect(page.getByRole('link', { name: 'Continue: ServiceDefaults and health checks' })).toHaveAttribute('href', defaults);
});

test('setup shows the first lab workflow and track requirements', async ({ page }) => {
  await page.goto('/get-started/');
  const steps = page.locator('.sl-steps > li');
  await expect(steps.nth(1)).toContainText('dotnet .academy/academy.cs start basics-add-apphost');
  await expect(steps.nth(2)).toContainText('aspire init --language csharp');
  await expect(steps.nth(3)).toContainText('Edit Bazaar.AppHost/AppHost.cs');
  await expect(steps.nth(4)).toContainText('dotnet ../.academy/academy.cs check');
  await page.getByRole('link', { name: 'JS and Python services (C# AppHost)', exact: true }).click();
  await expect(page.getByText('A running container runtime.', { exact: true })).toBeVisible();
  await expect(page.getByText('Node.js 20.19+ or 22.12+.')).toBeVisible();
  await expect(page.getByText('Python 3.11+ with pip and venv.')).toBeVisible();
  await expect(page.getByText('Your previous folder stays as it was.', { exact: false }).first()).toBeVisible();
  await page.getByRole('link', { name: 'Fix the request from the browser' }).last().click();
  await expect(page.getByRole('navigation', { name: 'Lesson position' })).toContainText('JS/Python · C# AppHost');
  await expect(page.locator('.academy-sidebar summary').filter({ hasText: 'JS/Python · C# AppHost' })).toBeVisible();
  await page.goto('/tracks/deploy/');
  await expect(page.getByText('Docker running with Docker Compose.')).toBeVisible();
});

for (const [status, message] of [[401, 'Your sign-in expired'], [503, 'progress server is unavailable']] as const) {
  test(`dashboard distinguishes an API ${status} from signing out`, async ({ page }) => {
    await signIn(page);
    await page.route('http://api.test/api/me', (route) => route.fulfill({ status }));
    await page.goto(lesson);
    await page.goto('/dashboard/');
    await expect(page.getByRole('link', { name: 'Continue: Add an AppHost' })).toHaveAttribute('href', lesson);
    await expect(page.locator('[data-sync-state]')).toContainText(message);
    await expect(page.locator('[data-milestones]')).toBeHidden();
  });
}

test('dashboard reports delete errors and keeps a successful deletion visible', async ({ page }) => {
  await signIn(page);
  let deletes = 0;
  await page.route('http://api.test/api/me', (route) => {
    if (route.request().method() !== 'DELETE') return route.fallback();
    return route.fulfill({ status: ++deletes === 1 ? 503 : 204 });
  });
  await page.goto('/dashboard/');
  page.on('dialog', (dialog) => dialog.accept());
  const button = page.getByRole('button', { name: 'Delete my account' });
  await button.click();
  await expect(page.locator('[data-delete-status]')).toContainText('Couldn’t delete');
  await button.click();
  await expect(page.locator('[data-delete-status]')).toContainText('Account deleted');
  await expect(button).toBeHidden();
  await expect(page.locator('[data-sync-state]')).toContainText('You’re signed out');
});

test('dev sign-in uses the API options and returns to the lesson', async ({ page }) => {
  await page.route('http://api.test/auth/status', (route) => route.fulfill({ json: { oauthConfigured: false, devLoginEnabled: true } }));
  await page.route('http://api.test/auth/dev', (route) => {
    expect(route.request().postDataJSON()).toEqual({ login: 'ada' });
    return route.fulfill({ json: { token: 'from-dev' } });
  });
  await page.route('http://api.test/api/me', (route) => route.fulfill({ json: profile }));
  await page.goto(lesson);
  await page.getByRole('link', { name: 'Sign in with GitHub to sync your progress' }).click();
  page.once('dialog', (dialog) => dialog.accept('ada'));
  await page.getByRole('button', { name: 'Sign in with GitHub' }).click();
  await expect(page).toHaveURL(lesson);
  await expect(page.getByRole('button', { name: 'Mark lesson complete (+20 XP)' })).toBeVisible();
});

test('configured OAuth takes precedence over dev login', async ({ page }) => {
  await page.route('http://api.test/auth/status', (route) => route.fulfill({ json: { oauthConfigured: true, devLoginEnabled: true } }));
  await page.route('http://api.test/auth/github/start?*', (route) => {
    const callback = new URL(new URL(route.request().url()).searchParams.get('returnTo')!);
    expect(callback.pathname).toBe('/signin/');
    expect(callback.searchParams.get('nonce')).toBeTruthy();
    return route.fulfill({ body: 'OAuth start' });
  });
  await page.goto('/signin/');
  await page.getByRole('button', { name: 'Sign in with GitHub' }).click();
  await expect(page).toHaveURL(/^http:\/\/api\.test\/auth\/github\/start/);
});

test('GitHub callback stores the token for a sign-in this tab started', async ({ page }) => {
  await page.route('http://api.test/api/me', (route) => route.fulfill({ json: profile }));
  await page.addInitScript(() => {
    if (location.pathname === '/signin/') sessionStorage.setItem('aspire-academy-nonce', 'n1');
  });
  await page.goto('/signin/?nonce=n1#token=from-github');
  await expect(page).toHaveURL('/dashboard/');
  expect(await page.evaluate(() => localStorage.getItem('aspire-academy-token'))).toBe('from-github');
  await expect(page.locator('[data-sync-state]')).toContainText('ada');
});

test('sign-in errors leave local learning available', async ({ page }) => {
  await page.goto('/signin/?nonce=other#token=other');
  await expect(page.locator('[data-signin-status]')).toContainText("didn't start in this tab");
  expect(await page.evaluate(() => localStorage.getItem('aspire-academy-token'))).toBeNull();
  await page.goto('/');
  await page.goto('/signin/#error=access_denied');
  await expect(page.locator('[data-signin-status]')).toHaveText('GitHub sign-in was declined. You can still learn locally.');
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`key pages have no serious or critical axe violations in ${colorScheme} mode`, async ({ page }) => {
    await page.emulateMedia({ colorScheme });
    await signIn(page);
    for (const path of ['/', lesson, '/get-started/', '/dashboard/']) {
      await page.goto(path);
      await expect(page.locator('html')).toHaveAttribute('data-theme', colorScheme);
      await expect(page.getByRole('button', { name: 'Search', exact: true })).toBeEnabled();
      if (path === lesson) await page.locator('.predict summary').first().click();
      if (path === '/dashboard/') {
        await page.getByText('Skill milestones', { exact: true }).click();
        await expect(page.getByText('Locked', { exact: true })).toBeVisible();
      }
      const { violations } = await new AxeBuilder({ page }).analyze();
      const serious = violations.filter((item) => item.impact === 'serious' || item.impact === 'critical');
      expect(serious.map(({ id, nodes }) => ({ id, targets: nodes.map((node) => node.target) })), `${path} (${colorScheme})`).toEqual([]);
    }
  });
}
