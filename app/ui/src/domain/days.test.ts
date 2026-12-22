import { expect, it } from 'vitest';
import { addDays, today } from './days';

it('knows the date at the place', () => {
  const now = new Date('2026-12-22T23:30:00Z');
  expect(today('Europe/Vienna', now)).toBe('2026-12-23');
  expect(today('America/New_York', now)).toBe('2026-12-22');
});

it('counts days over the end of a year and the change to summer time', () => {
  expect(addDays('2026-12-28', 6)).toBe('2027-01-03');
  expect(addDays('2027-03-27', 2)).toBe('2027-03-29');
});
