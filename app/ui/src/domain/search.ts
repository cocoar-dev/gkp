import type { Coverage, Position, SearchAnswer } from '../api/contracts';

/** West, south, east and north in degrees. */
export type Bounds = [number, number, number, number];

/** What the user asks for. The address of the page holds it, so that a search can be shared and goes back with the browser. */
export interface SearchState {
  q: string;
  categories: string[];
  features: string[];
  includeClosed: boolean;
  /** `yes` asks for what is open, `maybe` also for places whose hours nobody knows. */
  open: '' | 'yes' | 'maybe';
  /** The moment `open` is about, as `2026-12-26T18:00` in the time of each place. Null means now. */
  at: string | null;
  area: Bounds | null;
  /** Asks for what is within a walk of this position. An area replaces it. */
  near: Position | null;
}

export const EVERYTHING: SearchState = { q: '', categories: [], features: [], includeClosed: false, open: '', at: null, area: null, near: null };

type RouteQuery = Record<string, string | null | (string | null)[] | undefined>;

export function fromQuery(query: RouteQuery): SearchState {
  const text = (name: string) => {
    const value = query[name];
    return (Array.isArray(value) ? value[0] : value) ?? '';
  };
  const list = (name: string) => text(name).split(',').filter(Boolean);
  const open = text('open');
  const area = parseBounds(text('area'));
  return {
    q: text('q'),
    categories: list('category'),
    features: list('feature'),
    includeClosed: text('closed') === '1',
    open: open === 'yes' || open === 'maybe' ? open : '',
    at: isMoment(text('at')) ? text('at') : null,
    area,
    near: area ? null : parsePosition(text('near')),
  };
}

export function toQuery(state: SearchState): Record<string, string> {
  const query: Record<string, string> = {};
  if (state.q.trim()) query.q = state.q.trim();
  if (state.categories.length) query.category = state.categories.join(',');
  if (state.features.length) query.feature = state.features.join(',');
  if (state.includeClosed) query.closed = '1';
  if (state.open) query.open = state.open;
  if (state.open && state.at) query.at = state.at;
  if (state.area) query.area = state.area.join(',');
  else if (state.near) query.near = `${state.near.lat},${state.near.lon}`;
  return query;
}

/** A day such as the 31st of April has the right form and does not exist. */
function isMoment(text: string): boolean {
  if (!/^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(text)) return false;
  const moment = new Date(`${text}Z`);
  return !Number.isNaN(moment.getTime()) && moment.toISOString().startsWith(text);
}

function parsePosition(text: string): Position | null {
  const [lat, lon, ...rest] = text.split(',').map((part) => (part.trim() ? Number(part) : NaN));
  return !rest.length && Math.abs(lat!) <= 90 && Math.abs(lon!) <= 180 ? { lat: lat!, lon: lon! } : null;
}

export function parseBounds(text: string): Bounds | null {
  const numbers = text.split(',').map((part) => (part.trim() ? Number(part) : NaN));
  if (numbers.length !== 4 || !numbers.every(Number.isFinite)) return null;
  const [west, south, east, north] = numbers as Bounds;
  return west < east && south < north && Math.abs(south) <= 90 && Math.abs(north) <= 90 && west >= -180 && east <= 180 ? [west, south, east, north] : null;
}

/** The part of the world a map shows. A map zoomed far out goes past the edge of the world. */
export function clampBounds([west, south, east, north]: Bounds): Bounds {
  const round = (value: number) => Math.round(value * 1e5) / 1e5;
  const wrapped = east - west >= 360 ? 0 : Math.floor((west + 180) / 360) * 360;
  return [
    round(Math.max(-180, west - wrapped)),
    round(Math.max(-90, south)),
    round(Math.min(180, east - wrapped)),
    round(Math.min(90, north)),
  ];
}

/** Why there is nothing to show. Only a covered area allows the conclusion that the catalog has no such place. */
export type EmptyReason = 'not_covered' | 'partly_covered' | 'no_match' | 'no_area';

export function emptyReason({ coverage }: Pick<SearchAnswer, 'coverage'>): EmptyReason {
  const reasons: Record<Coverage, EmptyReason> = { none: 'not_covered', partly: 'partly_covered', covered: 'no_match', unknown: 'no_area' };
  return reasons[coverage];
}
