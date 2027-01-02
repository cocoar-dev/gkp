import { type Page, expect, test } from '@playwright/test';

const title = (page: Page) => page.getByRole('heading', { level: 1 });
const sources = (page: Page) => page.getByRole('list', { name: 'Quellen' }).getByRole('listitem');

test('a country is found by its name and kept up to date', async ({ page }) => {
  await page.goto('/admin/regions');
  await expect(page.getByRole('list', { name: 'Werden aktuell gehalten' }).getByRole('button', { name: 'Alderland Aktuell' })).toBeVisible();
  await page.getByRole('textbox', { name: 'Land oder Bundesstaat suchen' }).fill('gull');
  await page.getByRole('button', { name: 'Gullholm Nicht importiert' }).click();
  await expect(page).toHaveURL(/region=gullholm/);
  await expect(sources(page)).toHaveCount(0);

  await page.getByRole('button', { name: 'Aktuell halten' }).click();
  await expect(page.getByText('Gullholm wird ab jetzt aktuell gehalten')).toBeVisible();
  await expect(sources(page)).toHaveCount(3);
  await expect(sources(page).first()).toContainText('Kommt noch dran');
});

test('a region that is switched off keeps its places', async ({ page }) => {
  await page.goto('/admin/regions?region=northmere');
  await page.getByRole('button', { name: 'Beenden' }).click();
  const sure = page.getByRole('dialog', { name: 'Northmere nicht mehr aktuell halten?' });
  await expect(sure).toContainText('Die Orte bleiben.');
  await sure.getByRole('button', { name: 'Abbrechen' }).click();
  await expect(page.getByRole('button', { name: 'Beenden' })).toBeVisible();

  await page.getByRole('button', { name: 'Beenden' }).click();
  await sure.getByRole('button', { name: 'Beenden' }).click();
  await expect(page.getByRole('button', { name: 'Aktuell halten' })).toBeVisible();
  await expect(sources(page).first()).toContainText(/Orte/);
  await page.getByRole('button', { name: 'Alle Regionen' }).click();
  await expect(page.getByRole('list', { name: 'Einmal importiert' })).toContainText('Northmere');
});

test('a region that needs somebody says why and leads to the decision', async ({ page }) => {
  await page.goto('/admin/regions?region=tarvia');
  await expect(sources(page).filter({ hasText: 'Wikidata' })).toContainText('The source did not answer.');
  await page.getByRole('link', { name: 'Entscheiden' }).click();
  await expect(title(page)).toHaveText('Importe');
});

test('a click on the map chooses the country there', async ({ page }) => {
  // The map shows the chosen country in its middle. Another click there finds it again.
  await page.goto('/admin/regions?region=brackenia');
  await expect(title(page)).toHaveText('Brackenia');
  const map = page.getByRole('region', { name: 'Karte der Regionen' });
  await page.getByRole('button', { name: 'Alle Regionen' }).click();
  await expect(title(page)).toHaveText('Regionen');
  const { width, height } = (await map.boundingBox())!;
  await expect(async () => {
    await map.click({ position: { x: width / 2, y: height / 2 } });
    await expect(title(page)).toHaveText('Brackenia', { timeout: 500 });
  }).toPass();
});

test('without the import tool the page says that nobody fetches anything', async ({ page }) => {
  await page.route('**/api/v1/regions', async (route) => {
    const answer = await route.fetch();
    await route.fulfill({ response: answer, json: { ...(await answer.json()), tool: null } });
  });
  await page.goto('/admin/regions');
  await expect(page.getByText('Das Importwerkzeug läuft nicht')).toBeVisible();
});
