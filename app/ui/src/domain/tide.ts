import type { HoursDay } from '../api/contracts';

/** A day is a line from six in the morning to six in the next one, so that a night in a pub stays in one piece. */
const START = 6 * 60;
const DAY = 24 * 60;

const minutes = (time: string) => Number(time.slice(0, 2)) * 60 + Number(time.slice(3, 5));

/** Where a time of the day is on the line, in percent. Null before six: that is on the line of the day before. */
export function onLine(time: string): number | null {
  const at = minutes(time) - START;
  return at < 0 ? null : (at / DAY) * 100;
}

/** What is open on the line of a day, in percent. The hours before six are those of the day after. */
export function bars(days: Pick<HoursDay, 'intervals'>[], index: number): { left: number; width: number }[] {
  const pieces = [-1, 0, 1]
    .flatMap((offset) =>
      (days[index + offset]?.intervals ?? []).map(({ from, until, untilNextDay }) => ({
        from: Math.max(0, minutes(from) + offset * DAY - START),
        until: Math.min(DAY, minutes(until) + (untilNextDay ? DAY : 0) + offset * DAY - START),
      })),
    )
    .filter((piece) => piece.until > piece.from)
    .sort((a, b) => a.from - b.from);
  const whole: typeof pieces = [];
  for (const piece of pieces) {
    const last = whole.at(-1);
    // Open around the clock is one bar and not one until midnight and another one after it.
    if (last && piece.from <= last.until) last.until = Math.max(last.until, piece.until);
    else whole.push(piece);
  }
  return whole.map(({ from, until }) => ({ left: (from / DAY) * 100, width: ((until - from) / DAY) * 100 }));
}
