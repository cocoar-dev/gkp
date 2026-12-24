import { defineConfig } from '@playwright/test';

const port = 5191;

/** When the pictures are taken: the afternoon before Christmas Eve, when some of the samples are open and others are not. */
export const MOMENT = '2026-12-23T15:00:00Z';

export default defineConfig({
  testDir: 'pictures',
  // They only look, so that they can share the memory of the mock server.
  fullyParallel: true,
  workers: 3,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: { baseURL: `http://localhost:${port}`, locale: 'en-GB', timezoneId: 'Europe/Vienna', contextOptions: { reducedMotion: 'reduce' } },
  webServer: { command: `pnpm dev --port ${port} --strictPort`, port, reuseExistingServer: false, env: { MOCK_NOW: MOMENT } },
});
