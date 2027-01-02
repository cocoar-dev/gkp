import { mkdirSync, writeFileSync } from 'node:fs';
import { basename } from 'node:path';
import { type Locator, type Page, test } from '@playwright/test';
import { MOMENT } from '../pictures.config';

// The pictures of the documentation. `pnpm pictures` takes them in the light and in the dark appearance, from the sample
// data and at a fixed time, so that only a picture that looks different changes its file. `-g "place|search"` takes some.
// PICTURES_OUT names another folder, to look at them first.

const OUT = process.env.PICTURES_OUT ?? `${import.meta.dirname}/../../../docs/img`;

interface Scene {
  path: string;
  /** Who looks, by the names of the mock server. */
  user: 'editor' | 'reporter' | 'nobody';
  phone?: boolean;
  /** For a part that is higher than the screen. */
  tall?: boolean;
  /** What happens before the picture is taken. */
  steps?: (page: Page) => Promise<void>;
  /** The part of the page to show. Without it, what fits on the screen. */
  part?: (page: Page) => Locator;
}

const place = (n: number) => `/places/00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true });
const under = (heading: string) => (page: Page) => page.locator('section').filter({ has: page.getByRole('heading', { name: heading, exact: true }) }).last();
const tab = (name: string) => (page: Page) => page.getByRole('tab', { name, exact: true }).click();
const panel = (page: Page) => page.getByRole('tabpanel');
const CITY = 'area=16.33,48.194,16.395,48.222';

const scenes: Record<string, Scene> = {
  'sign-in': { path: '/', user: 'nobody' },
  home: { path: '/', user: 'reporter' },
  'home-phone': { path: '/', user: 'reporter', phone: true },
  'home-typing': {
    path: '/',
    user: 'reporter',
    steps: async (page) => {
      await page.getByRole('textbox', { name: 'Search places' }).fill('ca');
      await page.getByRole('list', { name: 'Search results' }).waitFor();
    },
  },
  search: { path: `/search?${CITY}`, user: 'reporter' },
  'search-open': { path: `/search?${CITY}&open=yes&at=2026-12-26T18:00`, user: 'reporter' },
  'search-phone': { path: `/search?${CITY}`, user: 'reporter', phone: true },
  place: { path: place(3), user: 'reporter' },
  'place-phone': { path: place(3), user: 'reporter', phone: true },
  hours: { path: place(10), user: 'reporter', part: under('Opening hours') },
  report: {
    path: place(9),
    user: 'reporter',
    steps: async (page) => {
      await button(page, 'Report').click();
      await button(page, 'Other opening hours').click();
      await page.getByRole('textbox').last().fill('Closed until 6 January, says a sign at the entrance.');
    },
    part: (page) => page.locator('.sheet').filter({ has: page.getByRole('heading', { name: 'What is wrong?' }) }),
  },
  connect: { path: '/connect', user: 'reporter' },
  conflict: { path: place(1), user: 'editor' },
  sources: { path: place(1), user: 'editor', tall: true, steps: tab('Sources'), part: panel },
  history: {
    path: place(1),
    user: 'editor',
    tall: true,
    steps: async (page) => {
      await tab('History')(page);
      await panel(page).locator('summary').first().click();
    },
    part: panel,
  },
  edit: { path: `${place(1)}/edit`, user: 'editor' },
  'edit-hours': { path: `${place(10)}/edit`, user: 'editor', tall: true, part: under('Opening hours') },
  'edit-origin': { path: `${place(3)}/edit`, user: 'editor', tall: true, part: under('Origin of the values') },
  reports: { path: '/reports', user: 'editor' },
  matching: { path: '/reviews/2', user: 'editor' },
  state: { path: '/admin/state', user: 'editor' },
  activities: { path: '/admin/activity', user: 'editor' },
  people: { path: '/admin/callers', user: 'editor' },
  regions: { path: '/admin/regions', user: 'editor' },
  region: { path: '/admin/regions?region=fairholm', user: 'editor' },
  runs: { path: '/admin/runs', user: 'editor' },
  schedule: {
    path: '/admin/runs', user: 'editor',
    steps: async (page) => {
      await page.getByRole('list', { name: 'Schedule' }).getByRole('button', { name: 'Change' }).nth(1).click();
      await page.getByRole('dialog', { name: 'OpenStreetMap' }).waitFor();
    },
    part: (page) => page.getByRole('dialog', { name: 'OpenStreetMap' }),
  },
  imports: { path: '/admin/imports', user: 'editor' },
  quality: { path: '/admin/quality', user: 'editor' },
};

/** The page once it stands still: the map draws in steps, and pictures fade in. */
async function shot(page: Page, part: Locator | undefined): Promise<string> {
  const devtools = await page.context().newCDPSession(page);
  const box = await part?.boundingBox();
  const clip = box ? { x: box.x - 16, y: box.y - 16, width: box.width + 32, height: box.height + 32, scale: 1 } : undefined;
  let before = '';
  for (let i = 0; i < 40; i++) {
    // The browser refuses while it has nothing drawn yet.
    const now = await devtools.send('Page.captureScreenshot', { format: 'webp', quality: 85, clip }).then((shown) => shown.data, () => '');
    if (now && now === before) return now;
    before = now;
    await page.waitForTimeout(250);
  }
  throw new Error('The page does not stand still.');
}

for (const [name, { path, user, phone, tall, steps, part }] of Object.entries(scenes)) {
  for (const colorScheme of ['light', 'dark'] as const) {
    test.describe(colorScheme, () => {
      test.use({ colorScheme, viewport: phone ? { width: 390, height: 844 } : { width: 1344, height: tall ? 2400 : 840 }, deviceScaleFactor: phone ? 2 : 1.25, hasTouch: phone });
      test(name, async ({ page, context, baseURL }) => {
        await context.addCookies([{ name: 'mock-user', value: user, url: baseURL! }]);
        await page.clock.setFixedTime(MOMENT);
        await page.route('https://pictures.example/*', (route) => route.fulfill({ path: `${import.meta.dirname}/photos/${basename(route.request().url())}` }));
        await page.goto(path);
        await page.getByRole('main').waitFor();
        await page.waitForLoadState('networkidle');
        await steps?.(page);
        const target = part?.(page);
        // In the middle, where no bar at the top or at the bottom covers it.
        await target?.evaluate((element) => element.scrollIntoView({ block: 'center' }));
        const picture = await shot(page, target);
        mkdirSync(OUT, { recursive: true });
        writeFileSync(`${OUT}/${name}-${colorScheme}.webp`, picture, 'base64');
      });
    });
  }
}
