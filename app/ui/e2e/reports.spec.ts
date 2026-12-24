import { type BrowserContext, expect, test } from '@playwright/test';

const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const as = (context: BrowserContext, user: string, baseURL: string) => context.addCookies([{ name: 'mock-user', value: user, url: baseURL }]);

test('somebody who may not edit reports what is wrong and sees what becomes of it', async ({ page, context, baseURL }) => {
  await as(context, 'reporter', baseURL!);
  await page.goto(`/places/${id(13)}`);
  await expect(page.getByRole('link', { name: 'Bearbeiten' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Melden' }).click();
  await expect(page.getByRole('heading', { name: 'Was stimmt nicht?' })).toBeFocused();
  await page.getByRole('button', { name: 'Etwas anderes' }).click();
  await page.getByRole('button', { name: 'Meldung senden' }).click();
  // Nobody could do anything with it.
  await expect(page.getByRole('textbox', { name: 'Beschreib es kurz' })).toHaveAttribute('aria-invalid', 'true');
  await page.getByRole('textbox', { name: 'Beschreib es kurz' }).fill('Der Saal 2 ist umgebaut.');
  await page.getByRole('button', { name: 'Meldung senden' }).click();
  await expect(page.getByText('Danke! Die Meldung liegt jetzt bei der Pflege.')).toBeFocused();
  const own = page.getByRole('article', { name: 'Gemeldet: Etwas anderes' });
  await expect(own).toContainText('Der Saal 2 ist umgebaut.');
  await expect(own).toContainText('liegt bei der Pflege');
  await expect(own.getByRole('button')).toHaveCount(0);

  await as(context, 'editor', baseURL!);
  await page.goto('/reports');
  const report = page.getByRole('article', { name: 'Kino Lichtspiel' });
  await expect(report).toContainText('Kim Beispiel');
  await report.getByRole('button', { name: 'Stimmt nicht' }).click();
  await page.getByRole('dialog').getByRole('textbox').fill('Das war schon immer so.');
  await page.getByRole('dialog').getByRole('button', { name: 'Stimmt nicht' }).click();
  await expect(page.getByText('Meldung abgelehnt')).toBeVisible();
  await expect(report).toHaveCount(0);

  await as(context, 'reporter', baseURL!);
  await page.goto('/reports');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Deine Meldungen');
  await expect(report).toContainText('Nicht übernommen');
  await expect(report).toContainText('Antwort: Das war schon immer so.');
  await expect(report).not.toContainText('Alex Example');
});

test('a report of a closed place is adopted with one change', async ({ page }) => {
  await page.goto('/reports');
  const report = page.getByRole('article', { name: 'Bistro Kleeblatt' });
  await report.getByRole('button', { name: 'Als geschlossen eintragen' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Bestätigen' }).click();
  await expect(page.getByText('Gespeichert. Die Meldung ist damit erledigt.')).toBeVisible();
  await expect(report).toHaveCount(0);

  await page.getByRole('link', { name: 'Erledigte zeigen' }).click();
  await expect(report).toContainText('Erledigt von Alex Example');
  await report.getByRole('link', { name: 'Bistro Kleeblatt' }).click();
  await expect(page.locator('header').filter({ hasText: 'Bistro Kleeblatt' })).toContainText('Dauerhaft geschlossen');
  await expect(page.getByText(/Meldung vom/).first()).toBeVisible();
});

test('the form shows the report it is about, and saving settles it', async ({ page }) => {
  await page.goto('/reports');
  const badge = page.getByRole('navigation', { name: 'Hauptnavigation' }).getByRole('link', { name: /Pflege/ });
  const open = Number((await badge.textContent())!.replace(/\D/g, ''));
  await page.getByRole('article', { name: 'Markt an der Brücke' }).getByRole('link', { name: 'Korrigieren' }).click();
  await expect(page.getByRole('article', { name: 'Gemeldet: Andere Öffnungszeiten' })).toContainText('only from 8:00');
  await expect(page.getByRole('textbox', { name: 'Notiz zur Quelle' })).toHaveValue(/^Meldung vom /);
  await page.getByRole('textbox', { name: 'Telefon' }).fill('+43 1 5550177');
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page).toHaveURL(new RegExp(`/places/${id(9)}$`));
  await expect(page.getByRole('article', { name: /^Gemeldet/ })).toHaveCount(0);
  await expect(badge).toContainText(String(open - 1));
});

test('a decision can be taken back, at the place as well', async ({ page }) => {
  await page.goto(`/places/${id(7)}`);
  const report = page.getByRole('article', { name: 'Gemeldet: Etwas anderes' });
  await report.getByRole('button', { name: 'Erledigt' }).click();
  await expect(report).toHaveCount(0);
  await page.getByRole('button', { name: 'Zurücknehmen' }).click();
  await expect(report).toContainText('Wieder geöffnet von Alex Example');
});

test('who may only read is not asked for reports', async ({ page, context, baseURL }) => {
  await as(context, 'reader', baseURL!);
  await page.goto(`/places/${id(3)}`);
  await expect(page.getByRole('heading', { name: 'Auf einen Blick' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Melden' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Meldungen' })).toHaveCount(0);
  await page.goto('/reports');
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();
});
