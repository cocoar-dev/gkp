import { type Page, expect, test } from '@playwright/test';

const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const field = (page: Page, name: string) => page.getByRole('textbox', { name, exact: true });

test('a contradiction is settled by the own value or by the source', async ({ page }) => {
  await page.goto(`/places/${id(1)}`);
  const hours = page.getByRole('region', { name: 'Eine Quelle widerspricht: Öffnungszeiten' });
  await expect(hours).toContainText('10:00 – 17:00');
  await expect(hours).toContainText('10:00 – 18:00');
  await hours.getByRole('button', { name: 'Meine Angabe bestätigen' }).click();
  await expect(page.getByText('Eigene Angabe bestätigt')).toHaveCount(1);
  await expect(hours).toHaveCount(0);

  const phone = page.getByRole('region', { name: 'Eine Quelle widerspricht: Telefon' });
  await phone.getByRole('button', { name: 'Quelle übernehmen' }).click();
  await expect(phone).toHaveCount(0);
  await expect(page.getByRole('link', { name: '+43 1 5550101' })).toBeVisible();
});

test('a short description is shown in the list and the details, and can be replaced', async ({ page }) => {
  await page.goto('/search?q=lindenplatz');
  const row = page.getByRole('link', { name: /Museum am Lindenplatz/ });
  await expect(row).toContainText('Kunstmuseum in Musterstadt');
  await expect(row).not.toContainText('art museum');
  await row.click();
  await expect(page.getByRole('banner').or(page.locator('header')).filter({ hasText: 'Museum am Lindenplatz' })).toContainText('Kunstmuseum in Musterstadt');

  await page.getByRole('link', { name: 'Bearbeiten' }).click();
  await expect(field(page, 'Kurzbeschreibung auf Englisch')).toHaveValue('art museum in Musterstadt');
  await field(page, 'Kurzbeschreibung auf Deutsch').fill('Gemälde aus fünf Jahrhunderten');
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page).toHaveURL(/\/places\/[^/]+$|\/places\/[^/]+\?/);
  await expect(page.getByText('Gemälde aus fünf Jahrhunderten').first()).toBeVisible();
});

test('a feature is entered with its theme, and the filter finds the place by it', async ({ page }) => {
  await page.goto(`/places/${id(14)}/edit`);
  const themed = page.getByRole('group', { name: 'Themenbar' });
  await themed.getByText('Themenbar', { exact: true }).click();
  await themed.getByRole('textbox', { name: 'Thema oder Hinweis auf Deutsch' }).fill('Krimis');
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page.locator('header').filter({ hasText: 'Stadtbibliothek Süd' })).toContainText('Themenbar: Krimis');

  await page.goto('/search?area=16.32,48.19,16.40,48.225');
  await page.getByRole('button', { name: 'Filter', exact: true }).click();
  await page.getByRole('group', { name: 'Merkmale' }).getByText('Themenbar').click();
  await expect(page).toHaveURL(/feature=themed/);
  const rows = page.getByRole('list', { name: 'Suchergebnisse' }).getByRole('listitem');
  await expect(rows).toHaveCount(1);
  await expect(rows).toContainText('Themenbar: Krimis');
  await page.getByRole('group', { name: 'Merkmale' }).getByText('Speakeasy').click();
  await expect(rows).toHaveCount(2);
  await expect(rows.filter({ hasText: 'Bar Nachtfalter' })).toContainText('Speakeasy: Tür im Innenhof');
});

test('a picture names its author and its license, and a person can put another one in its place', async ({ page }) => {
  const pictures = 'https://pictures.example/**';
  await page.route(pictures, (route) => route.fulfill({ contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="30" height="20"/>' }));
  await page.goto(`/places/${id(1)}`);
  const figure = page.getByRole('figure');
  await expect(figure.getByRole('img', { name: 'Museum am Lindenplatz' })).toBeVisible();
  await expect(figure).toContainText('Erika Muster');
  await expect(figure.getByRole('link', { name: 'CC BY-SA 4.0' })).toHaveAttribute('href', 'https://creativecommons.org/licenses/by-sa/4.0/');

  await page.getByRole('link', { name: 'Bearbeiten' }).click();
  await field(page, 'Lizenz').fill('');
  await expect(page.getByText('Lizenz gehören zusammen')).toHaveCount(1);
  await field(page, 'Lizenz').fill('CC0');
  await field(page, 'Link zur Lizenz').fill('');
  await field(page, 'Urheber').fill('Max Muster');
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(figure).toContainText('Max Muster · CC0 · Wikimedia Commons');

  // Somebody else has the pictures, and without them the place is still complete.
  await page.route(pictures, (route) => route.abort());
  await page.reload();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Museum am Lindenplatz');
  await expect(figure).toHaveCount(0);
});

test('a new place gets its position from the map and warns about a similar one', async ({ page }) => {
  await page.goto('/new');
  await field(page, 'Name').fill('Eissalon Polar');
  await page.getByRole('combobox', { name: 'Kategorie' }).click();
  await page.getByRole('option', { name: /Café/ }).click();
  await page.getByRole('region', { name: 'Karte', exact: true }).click({ position: { x: 300, y: 300 } });
  await expect(field(page, 'Breite')).not.toHaveValue('');
  // Next to the place that exists.
  await field(page, 'Breite').fill('48,2091');
  await field(page, 'Länge').fill('16,3809');
  await field(page, 'Länge').press('Tab');
  const hint = page.getByRole('alert').filter({ hasText: 'Gibt es diesen Ort schon?' });
  await expect(hint.getByRole('link', { name: /Eissalon Polar/ })).toBeVisible();

  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page).toHaveURL(/\/new/);
  await hint.getByRole('button', { name: 'Trotzdem neu anlegen' }).click();
  await expect(page).toHaveURL(/\/places\//);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Eissalon Polar');
  await expect(page.getByText('Redaktionell gepflegt')).toBeVisible();
});

for (const trouble of ['takes long', 'fails']) {
  test(`a place is not saved without a hint when the question for similar ones ${trouble}`, async ({ page }) => {
    let asked = 0;
    await page.route('**/api/v1/places/similar', async (route) => {
      if (++asked > 1) return route.continue();
      if (trouble === 'fails') return route.abort();
      await new Promise((resolve) => setTimeout(resolve, 1000));
      return route.continue();
    });
    await page.goto('/new');
    await page.getByRole('combobox', { name: 'Kategorie' }).click();
    await page.getByRole('option', { name: /Café/ }).click();
    await field(page, 'Breite').fill('48,2091');
    await field(page, 'Länge').fill('16,3809');
    await field(page, 'Name').fill('Eissalon Polar');
    const save = page.getByRole('button', { name: 'Speichern' });
    // While typing the question comes on its own, a quick click on save asks it itself.
    if (trouble === 'takes long') await expect.poll(() => asked).toBe(1);
    await save.click();
    if (trouble === 'fails') {
      await expect.poll(() => asked).toBe(1);
      await expect(save).toBeEnabled();
      await save.click();
    }
    await expect(page.getByRole('alert').filter({ hasText: 'Gibt es diesen Ort schon?' })).toBeVisible();
    await expect(page).toHaveURL(/\/new/);
  });
}

test('hours with a last admission are entered for one day and copied to all', async ({ page }) => {
  await page.goto(`/places/${id(7)}/edit`);
  await page.getByRole('group', { name: 'Status am Mo' }).getByRole('button', { name: 'Geöffnet' }).click();
  await field(page, 'Öffnet').fill('9');
  await field(page, 'Schließt').fill('17:30');
  await field(page, 'Letzter Einlass').fill('17');
  await field(page, 'Letzter Einlass').press('Tab');
  await page.getByRole('button', { name: 'Auf alle Tage übernehmen' }).click();
  await field(page, 'Notiz zur Quelle').fill('Sign at the door');
  await page.getByText('Dauerhaft festlegen').click();
  await page.getByRole('button', { name: 'Speichern' }).click();

  await expect(page).toHaveURL(new RegExp(`/places/${id(7)}`));
  await expect(page.getByText('09:00 – 17:30').first()).toBeVisible();
  await expect(page.getByText(/letzter Einlass 17:00/).first()).toBeVisible();
  await expect(page.getByText(/Sign at the door.*dauerhaft festgelegt/).first()).toBeVisible();
});

test('a change by somebody else keeps the own input', async ({ page, request }) => {
  await page.goto(`/places/${id(13)}/edit`);
  await field(page, 'Telefon').fill('+43 1 5550177');
  const { place } = await (await request.get(`/api/v1/places/${id(13)}`)).json();
  const other = await request.put(`/api/v1/places/${id(13)}/entries`, {
    headers: { 'X-GKP-Request': '1' },
    data: { expectedRevision: place.revision, entries: [{ attribute: 'website', value: 'https://kino-lichtspiel.example/', pinned: false }] },
  });
  expect(other.ok()).toBe(true);

  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page.getByText('Der Ort wurde inzwischen geändert.')).toBeVisible();
  await expect(field(page, 'Telefon')).toHaveValue('+43 1 5550177');
  await expect(field(page, 'Website')).toHaveValue('https://kino-lichtspiel.example/');
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(page.getByRole('link', { name: '+43 1 5550177' })).toBeVisible();
});

test('a duplicate is merged and its identifier leads to the other place', async ({ page }) => {
  await page.goto(`/places/${id(18)}`);
  await page.getByRole('button', { name: 'Weitere Aktionen' }).click();
  await page.getByRole('menuitem', { name: 'Mit anderem Ort zusammenführen' }).click();
  await expect(page.getByRole('menuitem')).toHaveCount(0);
  const dialog = page.getByRole('dialog');
  await dialog.getByPlaceholder('Name, Art oder Straße').fill('Bar Nachtfalter');
  await dialog.getByRole('radio', { name: /Bar Nachtfalter/ }).check();
  await dialog.getByRole('button', { name: 'Zusammenführen' }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Bar Nachtfalter');
  await page.goto(`/places/${id(18)}`);
  await expect(page.getByText('Der gesuchte Ort wurde mit diesem zusammengeführt.')).toBeVisible();
});
