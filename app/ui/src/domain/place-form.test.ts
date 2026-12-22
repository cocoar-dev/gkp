import { describe, expect, it } from 'vitest';
import type { Fact, PlaceProfile } from '../api/contracts';
import { changedAttributes, findProblems, rebase, toChange, toForm } from './place-form';

const fact = (key: string): Fact => ({ value: null, state: 'known', source: { key, name: key }, alternatives: [] });

const place: PlaceProfile = {
  id: '1',
  revision: 7,
  name: 'Lindenmuseum',
  aliases: ['Linden Museum'],
  category: 'museum',
  features: [],
  position: { lat: 48.2, lon: 16.37 },
  address: { street: 'Lindenplatz 1', locality: 'Wien', country: 'AT' },
  website: 'https://lindenmuseum.example/',
  phone: '+43 1 000000',
  operatingStatus: 'operational',
  openingHours: { weekly: [{ days: ['mo', 'tu'], intervals: [{ from: '09:00', until: '17:00' }] }] },
  curated: true,
  conflicts: [],
  facts: { phone: fact('editorial'), website: fact('overture'), name: fact('overture') },
};
const options = { url: ' https://lindenmuseum.example/visit ', note: '', observedOn: '2026-12-01', pinned: true, validUntil: null };

describe('saving a place', () => {
  it('sends nothing when nothing was changed', () => {
    expect(changedAttributes(toForm(place), toForm(place))).toEqual([]);
  });

  it('sends only the changed values, with their origin', () => {
    const form = toForm(place);
    form.name = ' Museum am Lindenplatz ';
    form.address.country = 'at';
    expect(toChange(form, toForm(place), options)).toEqual({
      entries: [
        {
          attribute: 'name',
          value: 'Museum am Lindenplatz',
          pinned: true,
          validUntil: null,
          origin: { url: 'https://lindenmuseum.example/visit', note: null, observedOn: '2026-12-01' },
        },
      ],
      retract: [],
    });
  });

  it('retracts an own value that was cleared, but cannot clear the one of a source', () => {
    const form = toForm(place);
    form.phone = '';
    form.website = '';
    expect(toChange(form, toForm(place), options).retract).toEqual(['website', 'phone']);
    expect(findProblems(form, toForm(place), place)).toEqual({ website: 'only_replace' });
  });

  it('sends a short description in the languages that have one', () => {
    const form = toForm(place);
    form.short_description.de = ' Kunstmuseum in Wien ';
    expect(toChange(form, toForm(place), options).entries.map((e) => [e.attribute, e.value])).toEqual([['short_description', { de: 'Kunstmuseum in Wien' }]]);
    const known = { ...place, shortDescription: { de: 'Kunstmuseum in Wien', en: null } };
    expect(changedAttributes(toForm(known), form)).toEqual([]);
  });

  it('sends what a place is besides its category, whatever the order', () => {
    const form = toForm(place);
    form.features = [{ key: 'themed', de: ' Gefängnis ', en: '' }, { key: 'speakeasy', de: '', en: '' }];
    expect(toChange(form, toForm(place), options).entries.map((e) => [e.attribute, e.value])).toEqual([
      ['features', [{ key: 'speakeasy', note: null }, { key: 'themed', note: { de: 'Gefängnis' } }]],
    ]);
    const known = { ...place, features: [{ key: 'speakeasy' }, { key: 'themed', note: { de: 'Gefängnis' } }] };
    expect(changedAttributes(form, toForm(known))).toEqual([]);
    form.features = [];
    expect(toChange(form, toForm(known), options).retract).toEqual(['features']);
  });

  it('sends a picture only with its page and its license', () => {
    const form = toForm(place);
    form.image.url = 'https://upload.example/a.jpg';
    expect(findProblems(form, toForm(place), place)).toEqual({ image: 'invalid' });
    Object.assign(form.image, { page: 'https://commons.example/a', license: ' CC0 ' });
    expect(findProblems(form, toForm(place), place)).toEqual({});
    expect(toChange(form, toForm(place), options).entries.map((e) => e.value)).toEqual([{ url: 'https://upload.example/a.jpg', page: 'https://commons.example/a', license: 'CC0' }]);
    form.image.licenseUrl = 'creativecommons.org';
    expect(findProblems(form, toForm(place), place)).toEqual({ image: 'invalid' });
  });

  it('needs name, category and position for a new place', () => {
    expect(findProblems(toForm(), toForm())).toEqual({ name: 'required', category: 'required', position: 'required' });
  });

  it('refuses links that are not of the web', () => {
    const form = toForm(place);
    form.website = 'javascript:alert(1)';
    expect(findProblems(form, toForm(place), place).website).toBe('invalid');
  });

  it('keeps my edits and takes over the ones of others after a conflict', () => {
    const form = toForm(place);
    form.name = 'Mine';
    const next = toForm({ ...place, name: 'Theirs', phone: '+43 1 111111' });
    const merged = rebase(form, toForm(place), next);
    expect([merged.name, merged.phone]).toEqual(['Mine', '+43 1 111111']);
    expect(changedAttributes(merged, next)).toEqual(['name']);
  });
});
