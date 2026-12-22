import { expect, test } from '@playwright/test';

const town = 'area=16.32,48.19,16.40,48.225';

test('list and map show the same places, and a category narrows both', async ({ page }) => {
  await page.goto(`/?${town}`);
  const list = page.getByRole('list', { name: 'Suchergebnisse' }).getByRole('listitem');
  const markers = page.getByRole('region', { name: 'Karte' }).locator('.leaflet-marker-icon');
  await expect(list).toHaveCount(24);
  await expect(markers).toHaveCount(24);

  await page.getByRole('button', { name: 'Natur' }).click();
  await expect(list.filter({ hasText: 'Rosenpark' })).toBeVisible();
  await expect(list.filter({ hasText: 'Museum' })).toHaveCount(0);
  await expect(markers).toHaveCount(await list.count());
});

test('a text finds a place outside of the visible area and leads to its details and back', async ({ page }) => {
  await page.goto(`/?${town}`);
  await page.getByRole('textbox', { name: 'Name oder Kategorie' }).fill('zoo waldrand');
  await page.getByRole('link', { name: /Zoo am Waldrand/ }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Zoo am Waldrand');
  await expect(page.getByText('09:00 – 16:30').first()).toBeVisible();
  await page.goBack();
  await expect(page.getByRole('textbox', { name: 'Name oder Kategorie' })).toHaveValue('zoo waldrand');
});

test('Enter asks for a text wherever it is, as waiting does, and the map goes to the places', async ({ page }) => {
  // The first visit: the map shows half of a continent, and that is the area of the first question.
  await page.goto('/');
  await expect(page).toHaveURL(/area=/);
  const text = page.getByRole('textbox', { name: 'Name oder Kategorie' });
  await text.fill('zoo waldrand');
  await text.press('Enter');
  await expect(page.getByRole('link', { name: /Zoo am Waldrand/ })).toBeVisible();
  await expect(page).not.toHaveURL(/area=/);
  await expect.poll(() => page.evaluate(() => JSON.parse(localStorage.getItem('gkp.map') ?? '{}').zoom as number)).toBeGreaterThan(12);
});

test('a place that may be somewhere else comes last and says so', async ({ page }) => {
  await page.goto('/?area=16.29,48.17,16.40,48.23');
  const last = page.getByRole('list', { name: 'Suchergebnisse' }).getByRole('link').last();
  await expect(last).toContainText('Spielplatz Drachennest');
  await expect(last).toContainText('Lage zweifelhaft');
  await last.click();
  await expect(page.getByText('Dieser Ort liegt vielleicht woanders.')).toBeVisible();
});

test('the map shows the surroundings of a place opened by its address, and stays for one chosen in the results', async ({ page }) => {
  const zoom = () => page.evaluate(() => JSON.parse(localStorage.getItem('gkp.map') ?? '{}').zoom as number | undefined);
  await page.goto('/places/00000000-0000-4000-8000-000000000001');
  await expect.poll(zoom).toBe(15);

  await page.goto(`/?${town}`);
  await expect(page.getByText('24 Treffer')).toBeVisible();
  const before = await zoom();
  expect(before).toBeLessThan(15);
  await page.getByRole('list', { name: 'Suchergebnisse' }).getByRole('link').first().click();
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  expect(await zoom()).toBe(before);
});

test('the moved map offers a search in its area', async ({ page }) => {
  await page.goto(`/?${town}`);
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
  await page.goto('/?area=2.2,48.8,2.4,48.9');
  await expect(page.getByRole('heading', { name: 'Dieses Gebiet ist nicht erfasst' })).toBeVisible();
  await page.goto('/?area=16.40,48.20,16.42,48.21');
  await expect(page.getByRole('heading', { name: 'Kein passender Ort im Katalog' })).toBeVisible();
});

test('unknown hours are not shown as closed', async ({ page }) => {
  await page.goto('/places/00000000-0000-4000-8000-000000000004');
  await expect(page.getByText('Es sind keine Öffnungszeiten bekannt.')).toBeVisible();
  await expect(page.getByText('Geschlossen', { exact: true })).toHaveCount(0);
});

test('a schedule tells its period and its exceptions', async ({ page }) => {
  await page.goto('/places/00000000-0000-4000-8000-000000000001');
  // The card about the contradicting source shows the same schedule.
  const facts = page.getByRole('tabpanel', { name: 'Überblick' });
  await expect(facts.getByText('gilt vom 1. Nov. 2026 bis 31. März 2027')).toBeVisible();
  const exception = facts.getByText('Geschlossen · Closed for the holidays').first();
  await expect(exception).toBeHidden();
  await facts.getByText('1 Ausnahme', { exact: true }).first().click();
  await expect(exception).toBeVisible();
  await expect(facts.getByText('24. Dez. 2026 – 25. Dez. 2026').first()).toBeVisible();
});

test('a reader sees places but nothing to change', async ({ page }) => {
  await page.route('**/api/v1/me', async (route) => {
    const response = await route.fetch();
    await route.fulfill({ response, json: { ...(await response.json()), permissions: ['read'] } });
  });
  await page.goto('/places/00000000-0000-4000-8000-000000000003');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Café Morgenrot');
  await expect(page.getByRole('button', { name: 'Bearbeiten' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Ort anlegen' })).toHaveCount(0);
  await page.goto('/imports');
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();
});
