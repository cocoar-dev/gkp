import { type Page, expect, test } from '@playwright/test';

const town = '/search?area=16.32,48.19,16.40,48.225';
const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const hits = (page: Page) => page.getByRole('list', { name: 'Suchergebnisse' }).getByRole('listitem');
const question = (page: Page) => page.getByRole('textbox', { name: 'Orte suchen' });
const zoom = (page: Page) => page.evaluate(() => JSON.parse(localStorage.getItem('gkp.map') ?? '{}').zoom as number | undefined);

test('the first page shows the region with its places and leads to a search', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sample City');
  await expect(page.getByRole('region', { name: /Karte mit \d+ Orten/ })).toBeVisible();
  await expect(page.getByRole('link', { name: /Bar Nachtfalter/ })).toContainText('Tür im Innenhof');
  await page.getByRole('link', { name: /Parks/ }).click();
  await expect(hits(page)).toHaveCount(2);

  await page.getByRole('link', { name: 'Entdecken' }).click();
  await question(page).fill('zoo waldrand');
  await question(page).press('Enter');
  await expect(page).toHaveURL(/\/search\?q=zoo/);
  await expect(hits(page)).toHaveCount(1);
});

test('the first page shows results while somebody types', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto('/');
  await expect(page.getByRole('region', { name: /Karte mit \d+ Orten/ })).toBeVisible();
  await question(page).fill('museum');
  await expect(hits(page).filter({ hasText: 'Museum am Lindenplatz' })).toBeVisible();
  await expect(page).toHaveURL('/');

  await page.keyboard.press('Escape');
  await expect(hits(page)).toHaveCount(0);
  await expect(question(page)).toBeFocused();

  await question(page).fill('zoo waldrand');
  await expect(hits(page)).toHaveCount(1);
  await page.keyboard.press('ArrowDown');
  await expect(hits(page).getByRole('link')).toBeFocused();
  await page.keyboard.press('ArrowUp');
  await expect(question(page)).toBeFocused();
  await page.getByRole('heading', { level: 1 }).click();
  await expect(hits(page)).toHaveCount(0);

  await question(page).fill('gibt es nicht');
  await expect(page.getByText('Kein Treffer')).toBeVisible();

  await question(page).fill('zoo waldrand');
  await hits(page).getByRole('link').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Zoo am Waldrand');
  expect(errors).toEqual([]);
});

test('the preview of the first page leads to all results', async ({ page }) => {
  await page.goto('/');
  await question(page).fill('museum');
  await page.getByRole('button', { name: 'Alle zeigen' }).click();
  await expect(page).toHaveURL(/\/search\?q=museum/);
  await expect(hits(page).filter({ hasText: 'Museum am Lindenplatz' })).toBeVisible();
});

test('the position of the user is asked for by a click only, and finds what is around it', async ({ page, context }) => {
  await context.setGeolocation({ latitude: 48.21012, longitude: 16.36531 });
  await page.goto('/');
  await context.grantPermissions(['geolocation']);
  await page.getByRole('button', { name: 'In der Nähe' }).click();
  // A hundred metres are good enough, and nobody needs to know more.
  await expect(page).toHaveURL(/near=48\.21,16\.365|near=48\.21%2C16\.365/);
  await expect(hits(page).filter({ hasText: 'Café Morgenrot' })).toContainText('1 Min. zu Fuß');
  await expect(hits(page).filter({ hasText: 'Zoo am Waldrand' })).toHaveCount(0);
});

test('list and map show the same places, and a category narrows both', async ({ page }) => {
  await page.goto(town);
  await expect(hits(page)).toHaveCount(24);
  await expect(page.getByRole('region', { name: 'Karte mit 24 Orten' })).toBeVisible();

  await page.getByRole('button', { name: 'Filter', exact: true }).click();
  await page.getByText('Alles: Natur').click();
  await expect(hits(page).filter({ hasText: 'Rosenpark' })).toBeVisible();
  await expect(hits(page).filter({ hasText: 'Museum' })).toHaveCount(0);
  await expect(page.getByRole('region', { name: `Karte mit ${await hits(page).count()} Orten` })).toBeVisible();
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Ohne „Natur“ suchen' }).click();
  await expect(hits(page)).toHaveCount(24);
});

test('a place on the map opens by a click', async ({ page }) => {
  await page.goto('/search?q=museum%20am%20lindenplatz');
  const map = page.getByRole('region', { name: 'Karte mit 1 Ort' });
  const { width, height } = (await map.boundingBox())!;
  await expect(async () => {
    // The only place is in the middle of what its name leaves. The map is gone when an earlier click worked, but slowly.
    if (await map.isVisible()) await map.click({ position: { x: width / 2 - 25, y: height / 2 }, timeout: 1000 });
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Museum am Lindenplatz', { timeout: 500 });
  }).toPass();
});

test('a text finds a place outside of the visible area and leads to its details and back', async ({ page }) => {
  await page.goto(town);
  await question(page).fill('zoo waldrand');
  await page.getByRole('link', { name: /Zoo am Waldrand/ }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Zoo am Waldrand');
  await expect(page.getByText('09:00 – 16:30').first()).toBeVisible();
  await page.goBack();
  await expect(question(page)).toHaveValue('zoo waldrand');
});

test('Enter asks for a text wherever it is, as waiting does, and the map goes to the places', async ({ page }) => {
  // Without a question the area of the map is the question.
  await page.goto('/search');
  await expect(page).toHaveURL(/area=/);
  await question(page).fill('zoo waldrand');
  await question(page).press('Enter');
  await expect(page.getByRole('link', { name: /Zoo am Waldrand/ })).toBeVisible();
  await expect(page).not.toHaveURL(/area=/);
  await expect.poll(() => zoom(page)).toBeGreaterThan(12);
});

test('a place that may be somewhere else comes last and says so', async ({ page }) => {
  await page.goto('/search?area=16.29,48.17,16.40,48.23');
  const last = hits(page).last();
  await expect(last).toContainText('Spielplatz Drachennest');
  await expect(last).toContainText('Lage zweifelhaft');
  await last.getByRole('link').click();
  await expect(page.getByText('Dieser Ort liegt vielleicht woanders.')).toBeVisible();
});

test('the search finds its map again after a place that was opened from it', async ({ page }) => {
  await page.goto(town);
  await expect(page.getByText('24 Treffer')).toBeVisible();
  const before = await zoom(page);
  expect(before).toBeLessThan(15);
  await hits(page).first().getByRole('link').click();
  await expect(page.getByRole('region', { name: /Karte mit/ })).toBeVisible();
  await page.getByRole('link', { name: 'Zurück zur Suche' }).click();
  await expect(page.getByText('24 Treffer')).toBeVisible();
  expect(await zoom(page)).toBeCloseTo(before!, 3);
});

test('the moved map offers a search in its area', async ({ page }) => {
  await page.goto(town);
  await expect(page.getByText('24 Treffer')).toBeVisible();
  await page.mouse.move(900, 200);
  await page.mouse.down();
  await page.mouse.move(900, 500, { steps: 5 });
  await page.mouse.up();
  await page.getByRole('button', { name: 'In diesem Ausschnitt suchen' }).click();
  await expect(page.getByText('24 Treffer')).toBeHidden();
  await expect(page).not.toHaveURL(/16\.32,48\.19/);
});

test('an empty answer tells an uncovered area from a covered one', async ({ page }) => {
  await page.goto('/search?area=2.2,48.8,2.4,48.9');
  await expect(page.getByRole('heading', { name: 'Dieses Gebiet ist nicht erfasst' })).toBeVisible();
  await page.goto('/search?area=16.40,48.20,16.42,48.21');
  await expect(page.getByRole('heading', { name: 'Kein passender Ort im Katalog' })).toBeVisible();
});

test('a search for what is open at a moment does not hide that many hours are unknown', async ({ page }) => {
  // A Saturday night.
  await page.goto(`${town}&open=yes&at=2026-12-26T23:00`);
  await expect(hits(page)).toHaveCount(2);
  await expect(hits(page).filter({ hasText: 'Bar Nachtfalter' })).toContainText('Offen bis 02:00');
  await expect(page.getByRole('button', { name: 'Offen: Sa., 26. Dez., 23:00' })).toBeVisible();
  await page.getByRole('button', { name: 'Auch zeigen' }).click();
  await expect(hits(page).filter({ hasText: 'Rosenpark' })).toContainText('Zeiten unbekannt');
  // The museum is closed then, and that is known.
  await expect(hits(page).filter({ hasText: 'Museum am Lindenplatz' })).toHaveCount(0);

  await page.goto(`${town}&open=yes&at=2026-12-26T23:00&category=museum`);
  await expect(page.getByRole('heading', { name: 'Nichts Passendes offen' })).toBeVisible();
});

test('unknown hours are not shown as closed', async ({ page }) => {
  await page.goto(`/places/${id(4)}`);
  await expect(page.getByText('Es sind keine Öffnungszeiten bekannt.')).toBeVisible();
  await expect(page.getByText('Zeiten unbekannt')).toBeVisible();
  await expect(page.getByText('Geschlossen', { exact: true })).toHaveCount(0);
});

test('a schedule tells its period and its exceptions', async ({ page }) => {
  await page.goto(`/places/${id(1)}`);
  // The card about the contradicting source shows the same schedule.
  const facts = page.getByRole('tabpanel', { name: 'Überblick' });
  await expect(facts.getByText('gilt vom 1. Nov. 2026 bis 31. März 2027')).toBeVisible();
  const exception = facts.getByText('Geschlossen · Closed for the holidays').first();
  await expect(exception).toBeHidden();
  await facts.getByText('1 Ausnahme', { exact: true }).first().click();
  await expect(exception).toBeVisible();
  await expect(facts.getByText('24. Dez. 2026 – 25. Dez. 2026').first()).toBeVisible();
});

test('a reader sees places but nothing to change', async ({ page, context, baseURL }) => {
  await context.addCookies([{ name: 'mock-user', value: 'reader', url: baseURL! }]);
  await page.goto(`/places/${id(3)}`);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Café Morgenrot');
  await expect(page.getByRole('heading', { name: 'Öffnungszeiten' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Bearbeiten' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Ort anlegen' })).toHaveCount(0);
  await page.goto('/imports');
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();
});

test('the page about assistants gives the address of the service', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await page.goto('/connect');
  await page.getByRole('button', { name: 'Adresse kopieren' }).click();
  await expect(page.getByRole('button', { name: 'Kopiert' })).toBeVisible();
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('https://places.example/mcp');
  await expect(page.getByText('claude mcp add --transport http gkp https://places.example/mcp')).toBeVisible();

  // A long command scrolls in its card.
  await page.setViewportSize({ width: 960, height: 800 });
  const inside = page.locator('.sheet').evaluate((sheet) => [...sheet.children].every((part) => part.getBoundingClientRect().right <= sheet.getBoundingClientRect().right));
  expect(await inside).toBe(true);
});

test.describe('on a phone', () => {
  test.use({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });

  test('the first page names the source of the chart where nothing covers it', async ({ page }) => {
    await page.goto('/');
    const source = page.locator('.maplibregl-ctrl-attrib');
    await expect(source).toHaveText('Sample map');
    // A click that something else would receive fails.
    await source.click({ trial: true });
  });

  test('the list turns to the map, and a place on it shows itself before it opens', async ({ page }) => {
    await page.goto('/search?q=museum%20am%20lindenplatz');
    await expect(hits(page)).toHaveCount(1);
    await page.getByRole('button', { name: 'Karte' }).tap();
    await expect(hits(page)).toBeHidden();
    const map = page.getByRole('region', { name: 'Karte mit 1 Ort' });
    const { width, height } = (await map.boundingBox())!;
    const card = page.getByRole('link', { name: /Museum am Lindenplatz/ });
    await expect(async () => {
      await map.tap({ position: { x: width / 2 - 25, y: height / 2 }, timeout: 1000 });
      await expect(card).toBeVisible({ timeout: 500 });
    }).toPass();
    await card.tap();
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Museum am Lindenplatz');
  });

  test('two opening times of a day leave room for the line of the day', async ({ page }) => {
    await page.goto('/search?q=morgenrot');
    await hits(page).first().click();
    const day = page.getByRole('listitem').filter({ hasText: '07:30 – 12:00, 13:00 – 19:00' }).first();
    expect((await day.locator('.line').boundingBox())!.width).toBeGreaterThan(110);
  });
});
