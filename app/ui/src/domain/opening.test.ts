import { expect, it } from 'vitest';
import type { OpeningAt } from '../api/contracts';
import { openingText } from './opening';

const at = '2026-12-26T18:00';
const text = (opening: Omit<OpeningAt, 'at'>) => openingText({ at, ...opening });

it('tells until when a place is open', () => {
  expect(text({ status: 'open', changesAt: '2026-12-26T23:30' })).toEqual({ key: 'openUntil', time: '23:30', soon: false });
  expect(text({ status: 'open', changesAt: '2026-12-27T02:00' })).toEqual({ key: 'openUntil', time: '02:00', soon: false });
  expect(text({ status: 'open', changesAt: '2026-12-26T19:00' }).soon).toBe(true);
  expect(text({ status: 'open', changesAt: '2027-01-01T00:00' })).toEqual({ key: 'open' });
  expect(text({ status: 'open' })).toEqual({ key: 'open' });
});

it('tells when a place opens again', () => {
  expect(text({ status: 'closed', changesAt: '2026-12-26T19:00' })).toEqual({ key: 'opensAt', time: '19:00' });
  expect(text({ status: 'closed', changesAt: '2026-12-27T10:00' })).toEqual({ key: 'opensTomorrow', day: '2026-12-27', time: '10:00' });
  expect(text({ status: 'closed', changesAt: '2026-12-29T10:00' })).toEqual({ key: 'opensOn', day: '2026-12-29', time: '10:00' });
  expect(text({ status: 'closed' })).toEqual({ key: 'closed' });
});

it('does not take unknown hours for closed', () => {
  expect(text({ status: 'unknown', changesAt: null })).toEqual({ key: 'unknown' });
});
