import type { Position, RegionName } from './api/contracts';
import type { Bounds } from './domain/search';
import { session } from './session';

/** An area with places. Several sources can describe the same one. */
export interface Region {
  key: string;
  name: string;
  bounds: Bounds;
}

/** The regions of the catalog, the largest first. */
export function regions(): Region[] {
  const known = new Map<string, Region & { records: number }>();
  for (const { region: key, bounds: b, records } of session.reference.coverage) {
    const other = known.get(key);
    const bounds: Bounds = other ? [Math.min(b[0], other.bounds[0]), Math.min(b[1], other.bounds[1]), Math.max(b[2], other.bounds[2]), Math.max(b[3], other.bounds[3])] : b;
    known.set(key, { key, name: regionName(key), bounds, records: Math.max(records, other?.records ?? 0) });
  }
  return [...known.values()].sort((a, b) => b.records - a.records);
}

/** The key of a region is its name in small letters: `new-york`. */
export const regionName = (key: string): string => key.replace(/(^|-)(\p{L})/gu, (_, dash: string, letter: string) => (dash ? ' ' : '') + letter.toUpperCase());

/** A country has its name in the language of the reader. The list of the import tool only has English ones. */
export function regionTitle({ key, name, countries, part }: RegionName, language: string): string {
  const [country, ...others] = countries;
  return (!part && country && !others.length && new Intl.DisplayNames(language, { type: 'region', fallback: 'none' }).of(country)) || (name ?? regionName(key));
}

/** The region around a position, or the largest one. */
export function covered(at?: Position): Region | undefined {
  const all = regions();
  return all.find((region) => isIn(region, at)) ?? all[0];
}

export const isIn = ({ bounds: [west, south, east, north] }: Region, at: Position | null | undefined): boolean =>
  !!at && at.lon >= west && at.lon <= east && at.lat >= south && at.lat <= north;
