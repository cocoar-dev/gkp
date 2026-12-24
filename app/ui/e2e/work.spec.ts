import { expect, test } from '@playwright/test';

test('a decided case leads to the next one', async ({ page }) => {
  await page.goto('/reviews');
  await page.getByRole('link', { name: /Mühlenwirt/ }).click();
  await expect(page.getByText('Andere Telefonnummer')).toBeVisible();
  await page.getByRole('button', { name: 'Zusammenführen' }).first().click();
  await expect(page.getByText('Entschieden')).toBeVisible();
  await expect(page).toHaveURL(/\/reviews\/2/);
  await page.getByRole('link', { name: 'Offene Fälle' }).click();
  await expect(page.getByText('2 Fälle warten, die bekanntesten zuerst.')).toBeVisible();
});

test('a checked delivery is published', async ({ page }) => {
  await page.goto('/imports');
  await page.getByRole('button', { name: 'Prüfen' }).click();
  await page.getByRole('button', { name: 'Veröffentlichen', exact: true }).first().click();
  await page.getByRole('dialog').getByRole('button', { name: 'Veröffentlichen' }).click();
  await expect(page.getByText('Wird veröffentlicht').first()).toBeVisible();
  await expect(page.getByText('Import veröffentlicht')).toBeVisible();
});

test('the language can be changed and stays', async ({ page }) => {
  await page.goto('/quality');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Datenqualität');
  await page.getByRole('button', { name: 'Einstellungen' }).click();
  await page.getByText('English').click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Data quality');
  await page.reload();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Data quality');
  // One clock for everything: opening hours have no AM and PM either.
  await page.goto('/admin/state');
  await expect(page.getByText(/running since \d+ \w+ \d{4}, \d\d:\d\d$/)).toBeVisible();
  // And one order of day and month: a date field writes them as every text does.
  await page.goto('/new');
  await expect(page.getByLabel('Observed on')).toHaveAttribute('placeholder', 'DD/MM/YYYY');
});
