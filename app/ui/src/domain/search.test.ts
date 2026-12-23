import { describe, expect, it } from 'vitest';
import { EVERYTHING, type SearchState, clampBounds, emptyReason, fromQuery, parseBounds, toQuery } from './search';

describe('the search in the address of the page', () => {
  it('comes back as it was', () => {
    const state: SearchState = { q: 'café am eck', categories: ['cafe', 'sight'], features: ['themed'], includeClosed: true, open: 'maybe', at: '2026-12-26T18:00', area: [16.2, 48.1, 16.5, 48.3], near: null };
    expect(fromQuery(toQuery(state))).toEqual(state);
    const nearby: SearchState = { ...EVERYTHING, open: 'yes', near: { lat: 48.2, lon: 16.3 } };
    expect(fromQuery(toQuery(nearby))).toEqual(nearby);
  });

  it('says nothing about what is not set', () => {
    expect(toQuery({ ...EVERYTHING, q: '  ' })).toEqual({});
    // A moment without a question about it.
    expect(toQuery({ ...EVERYTHING, at: '2026-12-26T18:00' })).toEqual({});
  });

  it('ignores an area nobody can search', () => {
    for (const text of ['', '1,2,3', '1,2,x,4', '16.5,48.1,16.2,48.3', '0,-95,1,2', ',,,']) expect(parseBounds(text), text).toBeNull();
  });
});

it('ignores what nobody can ask', () => {
  expect(fromQuery({ near: '95,16', at: 'tomorrow', open: 'no' })).toEqual(EVERYTHING);
  expect(fromQuery({ near: '48.2' })).toEqual(EVERYTHING);
  for (const at of ['2026-13-01T10:00', '2026-04-31T10:00', '2026-12-26T24:00']) expect(fromQuery({ at }), at).toEqual(EVERYTHING);
});

describe('the area of the map', () => {
  it('stays within the world', () => {
    expect(clampBounds([-300, -95, 300, 95])).toEqual([-180, -90, 180, 90]);
  });

  it('is the same place after the map went around the world', () => {
    expect(clampBounds([376.2, 48.1, 376.5, 48.3])).toEqual([16.2, 48.1, 16.5, 48.3]);
    expect(clampBounds([-343.8, 48.1, -343.5, 48.3])).toEqual([16.2, 48.1, 16.5, 48.3]);
  });
});

it('claims that there is nothing only where the catalog could know', () => {
  expect(emptyReason({ coverage: 'covered' })).toBe('no_match');
  expect(emptyReason({ coverage: 'none' })).toBe('not_covered');
  expect(emptyReason({ coverage: 'partly' })).toBe('partly_covered');
  expect(emptyReason({ coverage: 'unknown' })).toBe('no_area');
});
