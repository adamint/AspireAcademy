import { defineConfig, devices } from '@playwright/test';

// Smoke tests run against the static build with the API mocked, so CI doesn't need the backend.
export default defineConfig({
  testDir: 'tests',
  fullyParallel: true,
  reporter: process.env.CI ? 'github' : 'list',
  use: { baseURL: 'http://localhost:4329' },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: {
    command: 'npx astro build && npx astro preview --port 4329',
    env: { PUBLIC_API_URL: 'http://api.test' },
    url: 'http://localhost:4329',
    reuseExistingServer: !process.env.CI,
    timeout: 180_000,
  },
});
