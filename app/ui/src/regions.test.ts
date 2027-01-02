import { expect, it } from 'vitest';
import type { RegionInfo } from './api/contracts';
import { regionTitle } from './regions';

const region = (more: Partial<RegionInfo>): RegionInfo => ({ key: 'north-isle', countries: [], part: false, offered: true, on: false, state: 'available', sources: [], ...more });

it('a country has its name in the language of the reader', () => {
  expect(regionTitle(region({ name: 'Austria', countries: ['AT'] }), 'de')).toBe('Österreich');
  expect(regionTitle(region({ name: 'Austria', countries: ['AT'] }), 'en')).toBe('Austria');
});

it('a part of a country and several countries together keep the name of the list', () => {
  expect(regionTitle(region({ name: 'Florida', countries: ['US'], part: true }), 'de')).toBe('Florida');
  expect(regionTitle(region({ name: 'Ireland and Northern Ireland', countries: ['IE', 'GB'] }), 'de')).toBe('Ireland and Northern Ireland');
});

it('without a name the key has to do', () => {
  expect(regionTitle(region({}), 'de')).toBe('North Isle');
});
