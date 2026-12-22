import type { Coverage, SearchAnswer } from '../api/contracts';

/** West, south, east and north in degrees. */
export type Bounds = [number, number, number, number];

/** What the user asks for. The address of the page holds it, so that a search can be shared and goes back with the browser. */
export interface SearchState {
  q: string;
  categories: string[];
  features: string[];
  includeClosed: boolean;
  area: Bounds | null;
}

type RouteQuery = Record<string, string | null | (string | null)[] | undefined>;

export function fromQuery(query: RouteQuery): SearchState {
  const text = (name: string) => {
    const value = query[name];
    return (Array.isArray(value) ? value[0] : value) ?? '';
  };
  const list = (name: string) => text(name).split(',').filter(Boolean);
  return {
    q: text('q'),
    categories: list('category'),
    features: list('feature'),
    includeClosed: text('closed') === '1',
    area: parseBounds(text('area')),
  };
}

export function toQuery(state: SearchState): Record<string, string> {
  const query: Record<string, string> = {};
  if (state.q.trim()) query.q = state.q.trim();
  if (state.categories.length) query.category = state.categories.join(',');
  if (state.features.length) query.feature = state.features.join(',');
  if (state.includeClosed) query.closed = '1';
  if (state.area) query.area = state.area.join(',');
  return query;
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
