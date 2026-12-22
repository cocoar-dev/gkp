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
