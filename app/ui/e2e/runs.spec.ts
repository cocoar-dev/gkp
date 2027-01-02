import { type Page, expect, test } from '@playwright/test';

const schedule = (page: Page, source: string) => page.getByRole('list', { name: 'Zeitplan' }).getByRole('listitem').filter({ has: page.getByRole('heading', { name: source }) });
const past = (page: Page) => page.getByRole('list', { name: 'Bisherige Läufe' }).locator('> li');

test('shows what runs, what comes next and what became of the others', async ({ page }) => {
  await page.goto('/admin/runs');
  await expect(page.getByRole('list', { name: 'Jetzt' })).toContainText('OpenStreetMap · Fairholm');
  await expect(page.getByRole('list', { name: 'Als Nächstes' }).getByRole('listitem')).toHaveCount(8);
  await expect(past(page)).toHaveCount(20);
  await page.getByRole('button', { name: 'Ältere Läufe' }).click();
  await expect.poll(() => past(page).count()).toBeGreaterThan(20);

  const run = past(page).filter({ hasText: 'OpenStreetMap · Alderland' }).first();
  await expect(run).toContainText('Veröffentlicht');
  await expect(run.getByText('310 skipped without a usable name')).toBeHidden();
  await run.getByText('Einzelheiten').click();
  await expect(run.getByText('310 skipped without a usable name')).toBeVisible();
});

test('the hours of a source are changed by the clock of the reader', async ({ page }) => {
  await page.goto('/admin/runs');
  const wikidata = schedule(page, 'Wikidata');
  await expect(wikidata).toContainText('Alle 90 Tage, zwischen');
  await wikidata.getByRole('button', { name: 'Ändern' }).click();
  const dialog = page.getByRole('dialog', { name: 'Wikidata' });
  await dialog.getByRole('textbox', { name: 'Tage zwischen zwei Läufen' }).fill('60');
  await dialog.getByRole('textbox', { name: 'Von' }).fill('quatsch');
  await expect(dialog.getByRole('button', { name: 'Speichern' })).toBeDisabled();
  await dialog.getByRole('textbox', { name: 'Von' }).fill('1:30');
  await dialog.getByRole('textbox', { name: 'Bis' }).fill('6');
  await dialog.getByRole('button', { name: 'Speichern' }).click();
  await expect(wikidata).toContainText('Alle 60 Tage, zwischen 01:30 und 06:00 Uhr');
  await expect(wikidata).toContainText('Geändert von');

  await wikidata.getByRole('button', { name: 'Ändern' }).click();
  await dialog.getByRole('button', { name: 'Jederzeit' }).click();
  await dialog.getByRole('button', { name: 'Speichern' }).click();
  await expect(wikidata).toContainText('zu jeder Uhrzeit');
});

test('a source is paused and goes on', async ({ page }) => {
  await page.goto('/admin/runs');
  const overture = schedule(page, 'Overture Maps');
  await overture.getByRole('button', { name: 'Pausieren' }).click();
  await expect(overture).toContainText('Pausiert');
  await expect(overture.getByRole('button', { name: 'Jetzt starten' })).toHaveCount(0);
  await overture.getByRole('button', { name: 'Fortsetzen' }).click();
  await expect(overture).toContainText(/Nächster Lauf|gleich dran/);
});

test('a source is fetched for all regions once somebody is sure', async ({ page }) => {
  await page.goto('/admin/runs');
  const osm = schedule(page, 'OpenStreetMap');
  await osm.getByRole('button', { name: 'Jetzt starten' }).click();
  await page.getByRole('dialog', { name: 'OpenStreetMap für alle Regionen neu holen?' }).getByRole('button', { name: 'Jetzt starten' }).click();
  await expect(page.getByText('OpenStreetMap wird neu geholt')).toBeVisible();
  await expect(osm).toContainText('Ist gleich dran');
});

test('the runs of one region are reached from the region, and a failed one is tried again', async ({ page }) => {
  await page.goto('/admin/regions?region=tarvia');
  await page.getByRole('link', { name: 'Läufe dieser Region' }).click();
  await expect(page).toHaveURL(/runs\?region=tarvia/);
  await expect(past(page)).toHaveCount(5);
  await page.getByRole('button', { name: 'Mit Problemen' }).click();
  await expect(past(page)).toHaveCount(2);
  await expect(past(page).filter({ hasText: 'Overture Maps' }).getByRole('link', { name: 'Entscheiden' })).toBeVisible();
  const failed = past(page).filter({ hasText: 'Wikidata' });
  await expect(failed).toContainText('The source did not answer.');
  await failed.getByRole('button', { name: 'Noch einmal versuchen' }).click();
  await expect(page.getByText('Wikidata wird neu geholt')).toBeVisible();
  await page.getByRole('button', { name: 'Läufe aller Regionen zeigen statt nur Tarvia' }).click();
  await expect(page).not.toHaveURL(/region=/);
});

test('without the import tool the page says that nothing is fetched', async ({ page }) => {
  await page.route('**/api/v1/schedule', async (route) => {
    const answer = await route.fetch();
    await route.fulfill({ response: answer, json: { ...(await answer.json()), tool: null } });
  });
  await page.goto('/admin/runs');
  await expect(page.getByText('Das Importwerkzeug läuft nicht')).toBeVisible();
});
