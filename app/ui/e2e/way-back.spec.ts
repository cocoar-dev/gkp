import { type Page, expect, test } from '@playwright/test';

const town = '/search?area=16.32,48.19,16.40,48.225';
const scrolled = (page: Page, area: string) => page.locator(area).evaluate((element) => element.scrollTop);
const row = (page: Page, name: RegExp) => page.getByRole('link', { name });

test('the way back leads to the same place in the results', async ({ page }) => {
  await page.goto(town);
  await row(page, /Hallenbad Nordwind/).scrollIntoViewIfNeeded();
  const before = await scrolled(page, '.side');
  expect(before).toBeGreaterThan(0);
  await row(page, /Hallenbad Nordwind/).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Hallenbad Nordwind');
  expect(await scrolled(page, '.page')).toBe(0);

  await page.getByRole('link', { name: 'Zurück zur Suche' }).click();
  await expect(row(page, /Hallenbad Nordwind/)).toBeFocused();
  await expect(row(page, /Hallenbad Nordwind/)).toContainText('Zuletzt geöffnet');
  expect(await scrolled(page, '.side')).toBe(before);
});

test('the results say when the opened place is no longer among them', async ({ page }) => {
  await page.goto(town);
  await row(page, /Hallenbad Nordwind/).click();
  await page.getByRole('button', { name: 'Weitere Aktionen' }).click();
  await page.getByRole('menuitem', { name: 'Eintrag zurückziehen' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Eintrag zurückziehen' }).click();
  await expect(page.getByText('Dieser Eintrag ist zurückgezogen')).toBeVisible();

  await page.getByRole('link', { name: 'Zurück zur Suche' }).click();
  await expect(page.getByText('„Hallenbad Nordwind“ ist nicht mehr unter den Treffern.')).toBeInViewport();
  await expect(row(page, /Hallenbad Nordwind/)).toHaveCount(0);
});

test('the way back from an open case leads to its row', async ({ page }) => {
  await page.goto('/reviews');
  await row(page, /Ramen Kohaku/).click();
  await expect(page.getByRole('heading', { name: 'Beschreibt der Datensatz noch denselben Ort?' })).toBeFocused();
  await page.getByRole('link', { name: 'Offene Fälle' }).click();
  await expect(row(page, /Ramen Kohaku/)).toBeFocused();
});

test('saving an incomplete place leads to its first wrong field', async ({ page }) => {
  await page.goto('/new');
  await page.getByRole('textbox', { name: 'Name', exact: true }).fill('Eissalon');
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page.getByText('Bitte die markierten Felder prüfen.')).toBeVisible();
  await expect(page.getByRole('combobox', { name: 'Kategorie' })).toBeFocused();
});
