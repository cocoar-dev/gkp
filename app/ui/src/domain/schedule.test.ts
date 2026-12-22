import { describe, expect, it } from 'vitest';
import type { Schedule } from '../api/contracts';
import { isComplete, isKnown, readMonthDay, readTime, toPlan, toSchedule, weekLines } from './schedule';

const museum: Schedule = {
  weekly: [
    { days: ['tu', 'we', 'th', 'fr', 'sa', 'su'], intervals: [{ from: '10:00', until: '18:00', lastAdmission: '17:15' }] },
    { days: ['mo'], intervals: [] },
    { days: ['th'], season: { from: '11-15', until: '01-31' }, intervals: [{ from: '10:00', until: '21:00' }] },
  ],
  exceptions: [{ from: '2026-12-24', until: '2026-12-26', intervals: [], note: 'Closed over Christmas' }],
  publicHolidays: 'closed',
};

describe('the plan of a schedule', () => {
  it('keeps season, last admission, exceptions and holidays on the way there and back', () => {
    const back = toSchedule(toPlan(museum))!;
    expect(back.weekly).toEqual([
      { days: ['mo'], intervals: [] },
      { days: ['tu', 'we', 'th', 'fr', 'sa', 'su'], intervals: [{ from: '10:00', until: '18:00', lastAdmission: '17:15' }] },
      { days: ['th'], season: { from: '11-15', until: '01-31' }, intervals: [{ from: '10:00', until: '21:00' }] },
    ]);
    expect(back.exceptions).toEqual(museum.exceptions);
    expect(back.publicHolidays).toBe('closed');
  });

  it('writes no rule for a day nobody knows about, and a rule without hours for a closed one', () => {
    const plan = toPlan({ weekly: [{ days: ['mo'], intervals: [] }] });
    expect(plan.weeks[0]!.days.tu.status).toBe('unknown');
    expect(toSchedule(plan)!.weekly).toEqual([{ days: ['mo'], intervals: [] }]);
  });

  it('is no value at all when nothing is known', () => {
    expect(toSchedule(toPlan(null))).toBeNull();
  });

  it('lets the later rule win, as the engine does', () => {
    const plan = toPlan({
      weekly: [
        { days: ['mo', 'tu'], intervals: [{ from: '09:00', until: '17:00' }] },
        { days: ['tu'], intervals: [] },
      ],
    });
    expect(plan.weeks[0]!.days.mo.status).toBe('open');
    expect(plan.weeks[0]!.days.tu.status).toBe('closed');
  });

  it('is incomplete while an open day has no readable hours', () => {
    const plan = toPlan(museum);
    expect(isComplete(plan)).toBe(true);
    plan.weeks[0]!.days.tu.intervals[0]!.until = 'late';
    expect(isComplete(plan)).toBe(false);
    plan.weeks[0]!.days.tu = { status: 'open', intervals: [] };
    expect(isComplete(plan)).toBe(false);
  });

  it('puts consecutive days with the same hours into one line', () => {
    const lines = weekLines(toPlan(museum).weeks[0]!);
    expect(lines.map((line) => [line.first, line.last, line.status])).toEqual([
      ['mo', 'mo', 'closed'],
      ['tu', 'su', 'open'],
    ]);
  });
});

describe('a week', () => {
  it('is known when it says something about one day, open or closed', () => {
    const known = (schedule: Schedule) => toPlan(schedule).weeks.map(isKnown);
    expect(known({ weekly: [], exceptions: museum.exceptions })).toEqual([false]);
    expect(known({ weekly: [{ days: ['mo'], intervals: [] }] })).toEqual([true]);
  });
});

describe('what a person types', () => {
  it.each([
    ['9', '09:00'],
    ['930', '09:30'],
    ['9.30', '09:30'],
    [' 18:00 ', '18:00'],
    ['24:00', '24:00'],
    ['0', '00:00'],
  ])('reads %s as the time %s', (text, time) => expect(readTime(text)).toBe(time));

  it.each(['', '24:30', '25', '12:60', 'noon', '123456'])('does not read "%s" as a time', (text) => expect(readTime(text)).toBeNull());

  it.each([
    ['31.10.', '10-31'],
    ['1.4', '04-01'],
    ['02-29', '02-29'],
  ])('reads %s as the day %s', (text, day) => expect(readMonthDay(text)).toBe(day));

  it.each(['', '30.2.', '13-01', 'May'])('does not read "%s" as a day', (text) => expect(readMonthDay(text)).toBeNull());
});
