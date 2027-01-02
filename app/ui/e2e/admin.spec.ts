import { type Page, expect, test } from '@playwright/test';

const pages = (page: Page) => page.getByRole('navigation', { name: 'Verwaltung' }).getByRole('link');
const as = (page: Page, user: string, url: string) => page.context().addCookies([{ name: 'mock-user', value: user, url }]);

test('the administration opens with the state of the service', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('link', { name: 'Verwaltung' }).click();
  await expect(page).toHaveURL('/admin/state');
  await expect(page).toHaveTitle('Zustand · Ortskatalog');
  await expect(pages(page)).toHaveText(['Zustand', 'Tätigkeiten', 'Menschen und Dienste', 'Regionen', 'Läufe', 'Importe', 'Datenqualität']);
  // One delivery of the samples is always too old.
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Eine Sache braucht Aufmerksamkeit');
  await expect(page.getByRole('list', { name: 'Was Aufmerksamkeit braucht' })).toContainText(/OpenStreetMap für sample-city ist \d+ Tage alt/);
  await expect(page.getByText('Entwicklungsbenutzer, ohne Anmeldung')).toBeVisible();
  await page.getByRole('link', { name: 'Zu den Regionen' }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Regionen');
});

test('all is well when nothing needs attention', async ({ page }) => {
  await page.route('**/api/v1/admin/state', async (route) => {
    const answer = await route.fetch();
    await route.fulfill({ response: answer, json: { ...(await answer.json()), concerns: [] } });
  });
  await page.goto('/admin/state');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Alles läuft');
  await expect(page.getByRole('list', { name: 'Was Aufmerksamkeit braucht' })).toHaveCount(0);
});

test('a failed backup says since when there is none', async ({ page }) => {
  await page.route('**/api/v1/admin/state', async (route) => {
    const answer = await route.fetch();
    const backup = { finishedAt: '2026-12-22T02:30:00Z', succeeded: false, sizeBytes: null, note: 'Der Speicher ist voll.', lastSuccessAt: '2026-12-20T02:30:00Z' };
    await route.fulfill({ response: answer, json: { ...(await answer.json()), backup, concerns: ['backup_failed', 'backup_overdue'] } });
  });
  await page.goto('/admin/state');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('2 Dinge brauchen Aufmerksamkeit');
  await expect(page.getByText('Der Speicher ist voll. Zuletzt gelungen: 20.12.2026, 03:30.')).toBeVisible();
  await expect(page.getByText('Sicherung', { exact: true })).toHaveCount(0);
});

test('the activities can be narrowed to a topic and to a person', async ({ page }) => {
  await page.goto('/admin/activity');
  const items = page.getByRole('main').getByRole('listitem');
  await expect(items).toHaveCount(10);
  await page.getByRole('button', { name: 'Ältere zeigen' }).click();
  await expect(items.nth(10)).toBeVisible();
  await page.getByRole('button', { name: 'Meldungen' }).click();
  await expect(page).toHaveURL(/topic=reports/);
  await expect(page.getByText('Import geprüft')).toHaveCount(0);
  await page.getByRole('link', { name: 'Sam Probe' }).click();
  await expect(items).toHaveCount(1);
  await expect(items).toContainText('The stairs are closed at the moment.');
  await page.getByRole('button', { name: 'Nicht mehr nur Sam Probe zeigen' }).click();
  await expect(items).not.toHaveCount(1);
  await expect(page).toHaveURL(/topic=reports/);
});

test('without anybody the page says when somebody is shown', async ({ page }) => {
  await page.route('**/api/v1/admin/callers', (route) => route.fulfill({ json: [] }));
  await page.goto('/admin/callers');
  await expect(page.getByText('Wer den Katalog benutzt, steht hier nach etwa einer Minute.')).toBeVisible();
});

test('the people and services are shown with what they may do', async ({ page }) => {
  await page.goto('/admin/callers');
  const kim = page.getByRole('region', { name: 'Menschen' }).getByRole('row', { name: /Kim Beispiel/ });
  await expect(kim.getByRole('cell', { name: 'Ja' })).toHaveCount(2);
  await expect(kim.getByRole('cell', { name: 'Nein' })).toHaveCount(3);
  await expect(kim.getByRole('img', { name: 'An 3 von 30 Tagen benutzt' })).toBeVisible();
  await expect(page.getByRole('row', { name: /timetable-service/ })).toContainText('9.640');
  await expect(page.getByRole('link', { name: 'Benutzer und Gruppen verwalten' })).toHaveAttribute('href', 'https://id.example/people');
});

test('the administration shows who has access and ends a connection', async ({ page }) => {
  await page.goto('/admin/callers');
  await expect(page.getByRole('region', { name: 'Zugang, aber noch nicht gesehen' }).getByRole('listitem')).toContainText(['Alex Muster']);
  await expect(page.getByRole('region', { name: 'Gruppen' }).getByRole('listitem')).toHaveText(['Ortskatalog Pflege', 'Ortskatalog Tester', 'Verteiler (gibt keine Rechte)']);

  const connections = page.getByRole('region', { name: 'Verbundene Assistenten' });
  await expect(connections.getByRole('row', { name: /code-assistant/ })).toBeVisible();
  await connections.getByRole('button', { name: 'assistant.example von Kim Beispiel trennen' }).click();
  const sure = page.getByRole('dialog', { name: 'Verbindung trennen?' });
  await expect(sure).toContainText('„assistant.example“ von Kim Beispiel');
  await sure.getByRole('button', { name: 'Trennen' }).click();
  await expect(page.getByText('Verbindung getrennt')).toBeVisible();
  await expect(connections.getByRole('row', { name: /Kim Beispiel/ })).toHaveCount(0);
});

test('without an answer of the provider the page still shows who was here', async ({ page }) => {
  await page.route('**/api/v1/admin/directory', (route) => route.fulfill({ status: 503, json: { code: 'unavailable' } }));
  await page.goto('/admin/callers');
  await expect(page.getByRole('row', { name: /Kim Beispiel/ })).toBeVisible();
  await expect(page.getByText('Die Anmeldung sagt gerade nicht, wer Zugang hat')).toBeVisible();
});

test('everybody sees only what they may', async ({ page, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto('/admin');
  await expect(page).toHaveURL('/admin/quality');
  await expect(pages(page)).toHaveText(['Datenqualität']);
  await page.goto('/admin/callers');
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();

  await as(page, 'reporter', baseURL!);
  await page.goto('/admin');
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Verwaltung' })).toHaveCount(0);
});

test.describe('on a phone', () => {
  test.use({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });

  test('the row of pages shows the one that is open', async ({ page }) => {
    await page.goto('/admin/quality');
    await expect(pages(page).filter({ hasText: 'Datenqualität' })).toBeInViewport({ ratio: 0.9 });
    await expect(pages(page).first()).not.toBeInViewport();
    await page.goto('/admin/callers');
    await expect(page.getByRole('region', { name: 'Menschen' }).getByRole('row', { name: /Kim Beispiel/ })).toContainText('Suchen, Melden');
  });
});
