import { expect, it } from 'vitest';
import { bars, onLine } from './tide';

const day = (...intervals: [from: string, until: string, nextDay?: boolean][]) => ({
  intervals: intervals.map(([from, until, untilNextDay = false]) => ({ from, until, untilNextDay, lastAdmissionNextDay: false })),
});

it('keeps a night in one piece', () => {
  expect(bars([day(['18:00', '02:00', true]), day()], 0)).toEqual([{ left: 50, width: (8 / 24) * 100 }]);
});

it('shows a place that never closes as one line', () => {
  const always = day(['00:00', '24:00']);
  expect(bars([always, always], 0)).toEqual([{ left: 0, width: 100 }]);
});

it('shows a break, and an early morning at the end of the line before', () => {
  expect(bars([day(['12:00', '14:00'], ['18:00', '22:00'])], 0)).toHaveLength(2);
  const baker = [day(), day(['03:00', '12:00'])];
  expect(bars(baker, 0)).toEqual([{ left: 87.5, width: 12.5 }]);
  expect(bars(baker, 1)).toEqual([{ left: 0, width: 25 }]);
});

it('knows where a time is', () => {
  expect(onLine('06:00')).toBe(0);
  expect(onLine('18:00')).toBe(50);
  expect(onLine('03:00')).toBeNull();
});
