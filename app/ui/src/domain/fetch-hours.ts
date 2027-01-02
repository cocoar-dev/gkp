import { Temporal } from '@js-temporal/polyfill';
import type { ChangeSchedule } from '../api/contracts';

/** The time zone of the reader. */
export const here = (): string => Temporal.Now.timeZoneId();

/** The hours of a schedule by the clock of another zone, as they are on a day. */
export function inZone<T extends ChangeSchedule>(schedule: T, zone: string, now = new Date()): T {
  const day = Temporal.Instant.fromEpochMilliseconds(now.getTime()).toZonedDateTimeISO(schedule.zone).toPlainDate();
  const time = (text: string) => day.toZonedDateTime({ timeZone: schedule.zone, plainTime: text }).withTimeZone(zone).toPlainTime().toString({ smallestUnit: 'minute' });
  return { ...schedule, from: time(schedule.from), until: time(schedule.until), zone };
}

export const allDay = ({ from, until }: Pick<ChangeSchedule, 'from' | 'until'>): boolean => from === until;
