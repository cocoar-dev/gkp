import { expect, it } from 'vitest';
import { allDay, inZone } from './fetch-hours';

const schedule = { days: 14, paused: false, from: '21:00', until: '04:00', zone: 'UTC' };

it('shows the hours by the clock of the reader, in winter and in summer', () => {
  expect(inZone(schedule, 'Europe/Vienna', new Date('2026-12-23T15:00:00Z'))).toEqual({ ...schedule, from: '22:00', until: '05:00', zone: 'Europe/Vienna' });
  expect(inZone(schedule, 'Europe/Vienna', new Date('2026-07-01T15:00:00Z'))).toMatchObject({ from: '23:00', until: '06:00' });
});

it('leaves the hours of the own zone as they are', () => {
  const own = { ...schedule, from: '09:30', zone: 'Europe/Vienna' };
  expect(inZone(own, 'Europe/Vienna')).toEqual(own);
});

it('the same twice is the whole day, in every zone', () => {
  expect(allDay(inZone({ ...schedule, from: '00:00', until: '00:00' }, 'Asia/Kolkata'))).toBe(true);
  expect(allDay(schedule)).toBe(false);
});
