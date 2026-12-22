import { describe, expect, it } from 'vitest';
import { clampBounds, emptyReason, fromQuery, parseBounds, toQuery } from './search';

describe('the search in the address of the page', () => {
  it('comes back as it was', () => {
    const state = { q: 'café am eck', categories: ['cafe', 'sight'], features: ['themed'], includeClosed: true, area: [16.2, 48.1, 16.5, 48.3] as [number, number, number, number] };
    expect(fromQuery(toQuery(state))).toEqual(state);
  });

  it('says nothing about what is not set', () => {
    expect(toQuery({ q: '  ', categories: [], features: [], includeClosed: false, area: null })).toEqual({});
  });

  it('ignores an area nobody can search', () => {
    for (const text of ['', '1,2,3', '1,2,x,4', '16.5,48.1,16.2,48.3', '0,-95,1,2', ',,,']) expect(parseBounds(text), text).toBeNull();
  });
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
