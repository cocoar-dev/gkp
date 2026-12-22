import type { Interval, Schedule, ScheduleException, Season, Weekday } from '../api/contracts';

export const WEEKDAYS: Weekday[] = ['mo', 'tu', 'we', 'th', 'fr', 'sa', 'su'];

/** What is entered for one weekday. Nothing entered is `unknown`, which is not the same as closed. */
export interface DayPlan {
  status: 'unknown' | 'closed' | 'open';
  intervals: Interval[];
}

export interface WeekPlan {
  /** Null for the week that applies outside of all seasons. */
  season: Season | null;
  days: Record<Weekday, DayPlan>;
}

/** A schedule as a form shows it: one row per weekday instead of rules for groups of days. */
export interface SchedulePlan {
  weeks: WeekPlan[];
  exceptions: ScheduleException[];
  publicHolidays: 'regular' | 'closed' | null;
  validFrom: string | null;
  validUntil: string | null;
}

export function emptyWeek(season: Season | null): WeekPlan {
  const days = Object.fromEntries(WEEKDAYS.map((day) => [day, { status: 'unknown', intervals: [] }]));
  return { season, days: days as unknown as WeekPlan['days'] };
}

const copyInterval = ({ from, until, lastAdmission }: Interval): Interval => ({ from, until, lastAdmission: lastAdmission ?? null });

export function toPlan(schedule: Schedule | null | undefined): SchedulePlan {
  const weeks = [emptyWeek(null)];
  for (const rule of schedule?.weekly ?? []) {
    const same = (week: WeekPlan) => week.season?.from === rule.season?.from && week.season?.until === rule.season?.until;
    let week = weeks.find(same);
    if (!week) {
      week = emptyWeek({ from: rule.season!.from, until: rule.season!.until });
      weeks.push(week);
    }
    // The engine lets the later rule win, and so does this.
    for (const day of rule.days) {
      week.days[day] = { status: rule.intervals.length ? 'open' : 'closed', intervals: rule.intervals.map(copyInterval) };
    }
  }
  return {
    weeks,
    exceptions: (schedule?.exceptions ?? []).map((e) => ({ ...e, note: e.note ?? null, intervals: e.intervals.map(copyInterval) })),
    publicHolidays: schedule?.publicHolidays ?? null,
    validFrom: schedule?.validFrom ?? null,
    validUntil: schedule?.validUntil ?? null,
  };
}

function toInterval(interval: Interval): Interval {
  const from = readTime(interval.from) ?? interval.from;
  const until = readTime(interval.until) ?? interval.until;
  const last = interval.lastAdmission?.trim();
  return last ? { from, until, lastAdmission: readTime(last) ?? last } : { from, until };
}

/** Days with the same hours become one rule. Null when nothing is known. */
export function toSchedule(plan: SchedulePlan): Schedule | null {
  const weekly = plan.weeks.flatMap((week) => {
    const rules = new Map<string, { days: Weekday[]; intervals: Interval[] }>();
    for (const day of WEEKDAYS) {
      const { status, intervals } = week.days[day];
      if (status === 'unknown') continue;
      const hours = status === 'open' ? intervals.map(toInterval) : [];
      const key = JSON.stringify(hours);
      const rule = rules.get(key);
      if (rule) rule.days.push(day);
      else rules.set(key, { days: [day], intervals: hours });
    }
    return [...rules.values()].map((rule) => (week.season ? { ...rule, season: { ...week.season } } : rule));
  });
  if (!weekly.length && !plan.exceptions.length) return null;
  return {
    weekly,
    exceptions: plan.exceptions.map(({ from, until, intervals, note }) => ({
      from,
      until: until || from,
      intervals: intervals.map(toInterval),
      ...(note?.trim() ? { note: note.trim() } : {}),
    })),
    ...(plan.publicHolidays ? { publicHolidays: plan.publicHolidays } : {}),
    ...(plan.validFrom ? { validFrom: plan.validFrom } : {}),
    ...(plan.validUntil ? { validUntil: plan.validUntil } : {}),
  };
}

/** Reads `9`, `930`, `9:30` or `9.30` as `09:00` or `09:30`. Null when it is no time of a day. */
export function readTime(text: string): string | null {
  const match = /^(\d{1,2})(?:[:.]?(\d{2}))?$/.exec(text.trim());
  if (!match) return null;
  const [hours, minutes] = [Number(match[1]), Number(match[2] ?? 0)];
  if (minutes > 59 || hours * 60 + minutes > 1440) return null;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
}

/** Reads `31.10.`, `31.10` or `10-31` as `10-31`. */
export function readMonthDay(text: string): string | null {
  const local = /^(\d{1,2})\.\s?(\d{1,2})\.?$/.exec(text.trim());
  const iso = /^(\d{2})-(\d{2})$/.exec(text.trim());
  const [month, day] = local ? [Number(local[2]), Number(local[1])] : iso ? [Number(iso[1]), Number(iso[2])] : [0, 0];
  // A leap year, so that a season may end on 29 February.
  const date = new Date(Date.UTC(2024, month - 1, day));
  if (month < 1 || day < 1 || date.getUTCMonth() !== month - 1 || date.getUTCDate() !== day) return null;
  return `${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`;
}

/** Whether every field of the plan can be read. Contradictions between them are for the engine to find. */
export function isComplete(plan: SchedulePlan): boolean {
  const readable = (interval: Interval) =>
    readTime(interval.from) !== null &&
    readTime(interval.until) !== null &&
    (!interval.lastAdmission?.trim() || readTime(interval.lastAdmission) !== null);
  return (
    plan.weeks.every(
      (week) =>
        (!week.season || (readMonthDay(week.season.from) !== null && readMonthDay(week.season.until) !== null)) &&
        WEEKDAYS.every((day) => week.days[day].status !== 'open' || (week.days[day].intervals.length > 0 && week.days[day].intervals.every(readable))),
    ) && plan.exceptions.every((e) => e.from !== '' && e.intervals.every(readable))
  );
}

export interface WeekLine {
  first: Weekday;
  last: Weekday;
  status: DayPlan['status'];
  intervals: Interval[];
}

/** Whether the week says anything about one of its days. */
export const isKnown = (week: WeekPlan): boolean => WEEKDAYS.some((day) => week.days[day].status !== 'unknown');

/** Consecutive days with the same hours in one line. */
export function weekLines(week: WeekPlan): WeekLine[] {
  const lines: WeekLine[] = [];
  for (const day of WEEKDAYS) {
    const plan = week.days[day];
    const line = lines.at(-1);
    if (line && line.status === plan.status && JSON.stringify(line.intervals) === JSON.stringify(plan.intervals)) line.last = day;
    else lines.push({ first: day, last: day, status: plan.status, intervals: plan.intervals });
  }
  return lines;
}
