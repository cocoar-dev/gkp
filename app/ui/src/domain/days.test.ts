import { expect, it } from 'vitest';
import { addDays, since, today } from './days';

it('knows the date at the place', () => {
  const now = new Date('2026-12-22T23:30:00Z');
  expect(today('Europe/Vienna', now)).toBe('2026-12-23');
  expect(today('America/New_York', now)).toBe('2026-12-22');
});

it('counts days over the end of a year and the change to summer time', () => {
  expect(addDays('2026-12-28', 6)).toBe('2027-01-03');
  expect(addDays('2027-03-27', 2)).toBe('2027-03-29');
});

it('says how long ago something was', () => {
  const ago = (time: string) => since(time, new Date('2026-12-23T09:00:00Z'), 'Europe/Vienna');
  expect(ago('2026-12-23T09:00:20Z')).toEqual({ count: 0, unit: 'minute' });
  expect(ago('2026-12-23T08:01:00Z')).toEqual({ count: 59, unit: 'minute' });
  expect(ago('2026-12-22T23:30:00Z')).toEqual({ count: 9, unit: 'hour' });
  // Ten hours ago, but before midnight.
  expect(ago('2026-12-22T22:59:00Z')).toEqual({ count: 1, unit: 'day' });
  expect(ago('2026-12-17T12:00:00Z')).toEqual({ count: 6, unit: 'day' });
  expect(ago('2026-12-16T12:00:00Z')).toBeNull();
});
