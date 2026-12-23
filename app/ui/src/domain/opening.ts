import type { OpeningAt } from '../api/contracts';
import { addDays } from './days';

/** How to tell whether a place is open. `time` and `day` are when that changes. */
export interface OpeningText {
  key: 'open' | 'openUntil' | 'opensAt' | 'opensTomorrow' | 'opensOn' | 'closed' | 'unknown';
  time?: string;
  day?: string;
  /** It closes within the hour. */
  soon?: boolean;
}

const minutes = (moment: string) => Date.parse(`${moment}Z`) / 60_000;

export function openingText({ at, status, changesAt }: OpeningAt): OpeningText {
  if (status === 'unknown') return { key: 'unknown' };
  if (!changesAt) return { key: status };
  const [day, time] = [changesAt.slice(0, 10), changesAt.slice(11, 16)];
  if (status === 'open') {
    // Open for longer than a day is as good as always.
    const left = minutes(changesAt) - minutes(at);
    return left >= 24 * 60 ? { key: 'open' } : { key: 'openUntil', time, soon: left <= 60 };
  }
  const today = at.slice(0, 10);
  if (day === today) return { key: 'opensAt', time };
  return day === addDays(today, 1) ? { key: 'opensTomorrow', day, time } : { key: 'opensOn', day, time };
}
