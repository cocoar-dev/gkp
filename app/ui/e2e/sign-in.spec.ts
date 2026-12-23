import { type Page, expect, test } from '@playwright/test';

const as = (page: Page, user: string, url: string) => page.context().addCookies([{ name: 'mock-user', value: user, url }]);
const title = (page: Page) => page.getByRole('heading', { level: 1 });

async function askForCode(page: Page, email: string): Promise<void> {
  await page.getByLabel('E-Mail-Adresse').fill(email);
  await page.getByRole('button', { name: 'Code schicken' }).click();
}

async function signInWithCode(page: Page, email: string): Promise<void> {
  await askForCode(page, email);
  await expect(title(page)).toHaveText('Code eingeben');
  await expect(page.locator('.code input').first()).toBeFocused();
  await page.keyboard.type('123456');
}

/** A device that has a passkey ready and needs no finger. */
async function addDevice(page: Page): Promise<void> {
  const devtools = await page.context().newCDPSession(page);
  await devtools.send('WebAuthn.enable');
  await devtools.send('WebAuthn.addVirtualAuthenticator', {
    options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true },
  });
}

test.beforeEach(async ({ page, baseURL }) => {
  await as(page, 'nobody', baseURL!);
});

test('a code by e-mail signs in at the page somebody wanted to see', async ({ page }) => {
  await page.goto('/connect');
  await expect(title(page)).toHaveText('Willkommen an Bord');
  await expect(page).toHaveTitle('Anmelden · Ortskatalog');
  await page.getByRole('button', { name: 'Code schicken' }).click();
  await expect(page.getByText('Bitte eine E-Mail-Adresse eingeben.')).toBeAttached();
  await askForCode(page, 'reporter@example.org');
  await expect(page.getByText('Wenn reporter@example.org ein Konto hat')).toBeVisible();
  await expect(page.locator('.code input').first()).toBeFocused();
  await page.keyboard.type('654321');
  await expect(page.getByRole('alert')).toContainText('Dieser Code stimmt nicht oder gilt nicht mehr.');
  await expect(page.locator('.code input').first()).toBeFocused();
  await expect(page.locator('.code input').first()).toHaveValue('');
  await page.keyboard.type('123456');
  await expect(title(page)).toHaveText('Nächstes Mal ohne Code');
  await page.getByRole('button', { name: 'Später' }).click();
  await expect(page).toHaveURL('/connect');
  await expect(title(page)).toHaveText('Frag den Katalog dort, wo du gerade arbeitest');
});

test('nobody is asked about a passkey twice', async ({ page, baseURL }) => {
  await page.goto('/');
  await signInWithCode(page, 'reader@example.org');
  await page.getByRole('button', { name: 'Später' }).click();
  await expect(page.getByRole('button', { name: 'Einstellungen' })).toBeVisible();
  await as(page, 'nobody', baseURL!);
  await page.reload();
  await signInWithCode(page, 'reader@example.org');
  await expect(page.getByRole('button', { name: 'Einstellungen' })).toBeVisible();
});

test('a new code can be asked for after two minutes', async ({ page }) => {
  await page.clock.install();
  await page.goto('/');
  await askForCode(page, 'reader@example.org');
  const again = page.getByRole('button', { name: 'Neuen Code schicken' });
  await expect(again).toBeDisabled();
  await page.clock.fastForward('02:00');
  await again.click();
  await expect(page.getByText('Ein neuer Code ist unterwegs.')).toBeVisible();
  await expect(again).toBeDisabled();
  await expect(page.locator('.code input').first()).toBeFocused();
});

test('a passkey set up after a code signs in the next time', async ({ page }) => {
  await addDevice(page);
  await page.goto('/');
  await signInWithCode(page, 'carer@example.org');
  await page.getByRole('button', { name: 'Passkey einrichten' }).click();
  await page.getByRole('button', { name: 'Einstellungen' }).click();
  await page.getByRole('button', { name: 'Abmelden' }).click();
  await expect(title(page)).toHaveText('Willkommen an Bord');
  // The passkey comes first now.
  await expect(page.getByRole('main').getByRole('button').first()).toHaveText('Mit Passkey anmelden');
  await page.getByRole('button', { name: 'Mit Passkey anmelden' }).click();
  await page.getByRole('button', { name: 'Einstellungen' }).click();
  await expect(page.getByText('Sam Probe')).toBeVisible();
});

test('the settings set up a passkey', async ({ page, baseURL }) => {
  await as(page, 'reader', baseURL!);
  await addDevice(page);
  await page.goto('/');
  await page.getByRole('button', { name: 'Einstellungen' }).click();
  await page.getByRole('button', { name: 'Passkey einrichten' }).click();
  await expect(page.getByText('Passkey eingerichtet.')).toBeVisible();
});

test('a passkey needs a recent sign-in, and the next one offers it', async ({ page, baseURL }) => {
  await as(page, 'reader', baseURL!);
  await page.addInitScript(() => localStorage.getItem('gkp.passkey') ?? localStorage.setItem('gkp.passkey', 'later'));
  await page.route('**/auth/passkeys/begin', (route) => route.fulfill({ status: 400, json: { code: 'sign_in_again' } }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Einstellungen' }).click();
  await page.getByRole('button', { name: 'Passkey einrichten' }).click();
  await expect(page.getByText('nur in den ersten 15 Minuten nach dem Anmelden')).toBeVisible();
  expect(await page.evaluate(() => localStorage.getItem('gkp.passkey'))).toBeNull();
});

test('whoever closes the question for the passkey can go on', async ({ page }) => {
  await page.addInitScript(() => {
    navigator.credentials.get = () => Promise.reject(new DOMException('', 'NotAllowedError'));
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Mit Passkey anmelden' }).click();
  await expect(page.getByRole('alert')).toContainText('Es wurde kein Passkey verwendet.');
  await askForCode(page, 'reader@example.org');
  await expect(title(page)).toHaveText('Code eingeben');
});

test('the page says when it goes on, and where a second factor is asked for', async ({ page }) => {
  await page.goto('/search?q=Pub');
  await askForCode(page, 'often@example.org');
  await expect(page.getByRole('alert')).toContainText('In 12 Minuten geht es wieder.');
  await signInWithCode(page, 'careful@example.org');
  await expect(page.getByRole('alert')).toContainText('Dieses Konto braucht einen zweiten Faktor.');
  await expect(page.getByRole('link', { name: 'Dort anmelden' })).toHaveAttribute('href', '/auth/sign-in?returnUrl=%2Fsearch%3Fq%3DPub');
});

test('a browser that keeps no cookie hears of it', async ({ page }) => {
  await page.route('**/auth/code/redeem', (route) => route.fulfill({ status: 204 }));
  await page.goto('/');
  await signInWithCode(page, 'reader@example.org');
  await expect(page.getByRole('alert')).toContainText('Der Browser hat die Anmeldung nicht behalten.');
});

test('without a page of its own the app leads to the provider', async ({ page }) => {
  await page.route('**/auth/options', (route) => route.fulfill({ json: { ownPage: false } }));
  await page.route('**/auth/sign-in?*', (route) => route.fulfill({ contentType: 'text/html', body: '<h1>Provider</h1>' }));
  await page.goto('/connect');
  await expect(page.getByText('Anmeldung nötig')).toBeVisible();
  await page.getByRole('button', { name: 'Anmelden' }).click();
  await expect(page).toHaveURL('/auth/sign-in?returnUrl=%2Fconnect');
});

const place = '00000000-0000-4000-8000-000000000003';
const phone = (page: Page) => page.getByRole('textbox', { name: 'Telefon', exact: true });

test('a session that ends takes nothing with it, and what waited goes on', async ({ page, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto(`/places/${place}/edit`);
  await phone(page).fill('+43 1 5550199');
  await as(page, 'nobody', baseURL!);
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(title(page).filter({ visible: true })).toHaveText('Die Sitzung ist abgelaufen');
  await expect(page.getByText('Das hat nicht geklappt')).toHaveCount(0);
  await signInWithCode(page, 'carer@example.org');
  await page.getByRole('button', { name: 'Später' }).click();
  await expect(page.getByRole('link', { name: '+43 1 5550199' })).toBeVisible();
});

test('a page that was asked for after the session ended is there after signing in', async ({ page, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto('/connect');
  await as(page, 'nobody', baseURL!);
  await page.getByRole('link', { name: 'Pflege' }).click();
  await expect(title(page).filter({ visible: true })).toHaveText('Die Sitzung ist abgelaufen');
  await signInWithCode(page, 'carer@example.org');
  await page.getByRole('button', { name: 'Später' }).click();
  await expect(page).toHaveURL('/reports');
  await expect(page.getByRole('main').getByRole('listitem').first()).toBeVisible();
  await expect(page.getByText('Das hat nicht geklappt')).toHaveCount(0);
});

test('an open dialog makes way for the sign-in page', async ({ page, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto(`/places/${place}`);
  await page.getByRole('button', { name: 'Weitere Aktionen' }).click();
  await page.getByRole('menuitem', { name: 'Mit anderem Ort zusammenführen' }).click();
  await as(page, 'nobody', baseURL!);
  await page.getByPlaceholder('Name, Art oder Straße').fill('Bar Nachtfalter');
  await expect(title(page).filter({ visible: true })).toHaveText('Die Sitzung ist abgelaufen');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await page.getByLabel('E-Mail-Adresse').focus();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Code schicken' })).toBeFocused();
  await signInWithCode(page, 'carer@example.org');
  await page.getByRole('button', { name: 'Später' }).click();
  await expect(page.getByRole('button', { name: 'Weitere Aktionen' })).toBeVisible();
});

test('somebody else does not find what the person before had open', async ({ page, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto(`/places/${place}/edit`);
  await phone(page).fill('+43 1 5550188');
  await as(page, 'nobody', baseURL!);
  await page.getByRole('button', { name: 'Speichern' }).click();
  await signInWithCode(page, 'reader@example.org');
  await page.getByRole('button', { name: 'Später' }).click();
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();
  await expect(phone(page)).toHaveCount(0);
});

test('a tab hears who signs in in another one', async ({ page, context, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto(`/places/${place}/edit`);
  await phone(page).fill('+43 1 5550188');
  await as(page, 'nobody', baseURL!);
  const other = await context.newPage();
  await other.goto('/');
  await signInWithCode(other, 'reader@example.org');
  await expect(page.getByText('Für diese Seite fehlt die Berechtigung.')).toBeVisible();
  await expect(phone(page)).toHaveCount(0);

  // The passkey was offered to the one before.
  await expect(other.getByRole('button', { name: 'Später' })).toBeVisible();
  await as(page, 'carer', baseURL!);
  await page.reload();
  await expect(phone(page)).toBeVisible();
  await expect(other.getByRole('button', { name: 'Später' })).toHaveCount(0);
  await expect(other.getByRole('button', { name: 'Einstellungen' })).toBeVisible();
});

test('signing in again in one tab lets the others go on', async ({ page, context, baseURL }) => {
  await as(page, 'carer', baseURL!);
  await page.goto(`/places/${place}/edit`);
  await phone(page).fill('+43 1 5550188');
  await as(page, 'nobody', baseURL!);
  await page.getByRole('button', { name: 'Speichern' }).click();
  await expect(title(page)).toHaveText('Die Sitzung ist abgelaufen');
  const other = await context.newPage();
  await other.goto('/');
  await signInWithCode(other, 'carer@example.org');
  await expect(page.getByRole('button', { name: 'Weitere Aktionen' })).toBeVisible();
});
