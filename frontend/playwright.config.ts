import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './e2e',
  timeout: 45_000,
  use: { baseURL: 'http://localhost:4200', trace: 'retain-on-failure', ...devices['Desktop Chrome'] },
  reporter: 'list',
});
