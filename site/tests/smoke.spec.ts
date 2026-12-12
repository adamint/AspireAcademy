import { expect, test, type Page } from '@playwright/test';

const profile = {
  login: 'ada',
  name: 'Ada',
  avatarUrl: null,
  xp: 120,
  weeklyXp: 120,
  level: 2,
  levelXp: 100,
  nextLevelXp: 250,
  streak: 3,
  longestStreak: 5,
  hideFromLeaderboard: false,
  lessons: ['basics/01-meet-bazaar'],
  challenges: ['basics-add-apphost'],
  quizzes: [],
  achievements: { 'first-lesson': '2026-12-09T10:00:00Z' },
};

async function signIn(page: Page) {
  await page.addInitScript(() => localStorage.setItem('aspire-academy-token', 'test-token'));
  await page.route('http://api.test/api/me', (route) => route.fulfill({ json: profile }));
}

test('home page shows the tracks and the community label', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Learn Aspire by building with it' })).toBeVisible();
  await expect(page.getByText('Community project').first()).toBeVisible();
  await page.getByRole('link', { name: /1\. Add Aspire to an existing app/ }).click();
  await expect(page).toHaveURL(/\/tracks\/basics\/01-meet-bazaar\/$/);
});

test('lesson with a challenge shows the start command, and asks to sign in to track progress', async ({ page }) => {
  await page.goto('/tracks/basics/02-add-an-apphost/');
  await expect(page.getByRole('heading', { name: 'Your challenge' })).toBeVisible();
  await expect(page.locator('.try-it pre')).toContainText('aspire-academy start basics-add-apphost');
  await expect(page.getByRole('link', { name: 'Sign in with GitHub to track your progress' })).toBeVisible();
  await expect(page.getByRole('button', { name: /Mark lesson complete/ })).toBeHidden();
});

test('signed-in learner can complete a lesson', async ({ page }) => {
  await signIn(page);
  await page.route('http://api.test/api/me/lessons/basics/02-add-an-apphost/complete', (route) =>
    route.fulfill({ json: { xp: 20, newAchievements: [], alreadyDone: false, profile: { ...profile, xp: 140 } } }),
  );
  await page.goto('/tracks/basics/02-add-an-apphost/');
  await expect(page.getByRole('banner').locator('[data-account]')).toContainText('ada');
  await expect(page.getByText('You passed this challenge.')).toBeVisible();
  await page.getByRole('button', { name: 'Mark lesson complete (+20 XP)' }).click();
  await expect(page.locator('[data-complete-status]')).toContainText('+20 XP, level 2');
});

test('dashboard shows level, track progress and earned achievements', async ({ page }) => {
  await signIn(page);
  await page.goto('/dashboard/');
  await expect(page.locator('[data-level]')).toHaveText('2');
  await expect(page.locator('[data-streak]')).toHaveText('3');
  await expect(page.locator('[data-track-list]')).toContainText('1/5 lessons, 1/4 challenges, quiz not taken');
  await expect(page.locator('[data-achievement="first-lesson"]')).toHaveClass(/earned/);
  await expect(page.locator('[data-achievement="first-check"]')).not.toHaveClass(/earned/);
});

test('leaderboard switches between weekly and all time', async ({ page }) => {
  await page.route('http://api.test/api/leaderboard/*', (route) => {
    const login = route.request().url().endsWith('weekly') ? 'weekly-winner' : 'all-time-winner';
    return route.fulfill({ json: { entries: [{ rank: 1, login, avatarUrl: null, xp: 500, level: 4 }] } });
  });
  await page.goto('/leaderboard/');
  await expect(page.locator('[data-rows]')).toContainText('weekly-winner');
  await page.getByRole('tab', { name: 'All time' }).click();
  await expect(page.locator('[data-rows]')).toContainText('all-time-winner');
});

test('GitHub sign-in callback stores the token and returns to the dashboard', async ({ page }) => {
  await page.route('http://api.test/api/me', (route) => route.fulfill({ json: profile }));
  await page.addInitScript(() => {
    if (!sessionStorage.getItem('seeded')) {
      sessionStorage.setItem('seeded', '1');
      sessionStorage.setItem('aspire-academy-nonce', 'n1');
    }
  });
  await page.goto('/signin/?nonce=n1#token=from-github');
  await expect(page).toHaveURL(/\/dashboard\/$/);
  expect(await page.evaluate(() => localStorage.getItem('aspire-academy-token'))).toBe('from-github');
  await expect(page.locator('[data-level]')).toHaveText('2');
});

test("a sign-in link this tab didn't start is ignored", async ({ page }) => {
  await page.goto('/signin/?nonce=attacker#token=attacker-token');
  await expect(page.locator('[data-signin-status]')).toContainText("didn't start in this tab");
  expect(await page.evaluate(() => localStorage.getItem('aspire-academy-token'))).toBeNull();
});

test('quiz shows explanations and never ships the answers in the page', async ({ page }) => {
  const html = await (await page.request.get('/tracks/basics/quiz/')).text();
  expect(html).not.toContain('explanation:');
  expect(html).not.toContain('A reference is what passes');

  await page.route('http://api.test/api/quizzes/basics-quiz/check', (route) =>
    route.fulfill({
      json: {
        correct: 5,
        total: 5,
        passed: true,
        results: Array.from({ length: 5 }, () => ({ correct: true, answer: 0, explanation: 'Because.' })),
        award: null,
      },
    }),
  );
  await page.goto('/tracks/basics/quiz/');
  for (let i = 0; i < 5; i++) await page.locator(`[data-question="${i}"] input`).first().check();
  await page.getByRole('button', { name: 'Check my answers' }).click();
  await expect(page.locator('[data-quiz-status]')).toContainText('5/5 right. You passed. Sign in to earn XP for it.');
  await expect(page.locator('.explanation').first()).toContainText('Because.');
});
