/** The date at a place, which may differ from the date of the reader. */
export function today(timeZone: string | null | undefined, now = new Date()): string {
  // The Swedish format is the one of ISO 8601.
  return new Intl.DateTimeFormat('sv-SE', { dateStyle: 'short', timeZone: timeZone ?? undefined }).format(now);
}

export function addDays(date: string, days: number): string {
  const day = new Date(`${date}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + days);
  return day.toISOString().slice(0, 10);
}

/** How long ago a moment is, as people say it: by the clock on the same day, then by the calendar. Null when only a date helps. */
export function since(time: string, now = new Date(), timeZone?: string): { count: number; unit: 'minute' | 'hour' | 'day' } | null {
  const [then, here] = [today(timeZone, new Date(time)), today(timeZone, now)];
  if (then >= here) {
    // The clocks of the service and the reader may differ a little.
    const minutes = Math.max(0, Math.floor((now.getTime() - new Date(time).getTime()) / 60_000));
    return minutes < 60 ? { count: minutes, unit: 'minute' } : { count: Math.floor(minutes / 60), unit: 'hour' };
  }
  const days = Math.round((Date.parse(here) - Date.parse(then)) / 86_400_000);
  return days < 7 ? { count: days, unit: 'day' } : null;
}
