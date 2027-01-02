import type { Feature, MultiPolygon, Polygon, Position } from 'geojson';
import type { RegionInfo, RegionShapes, RegionState } from '../src/api/contracts';

// An invented continent around the invented town, with countries of its own. Nothing of it is a real border.

const CORNERS: Record<string, [lon: number, lat: number]> = {
  A: [-3, 50], B: [1, 55], C: [8, 57.5], D: [15, 56], E: [22, 58], F: [30, 56.5], G: [37, 52], H: [39, 46], I: [35, 41], J: [28, 39], K: [22, 41],
  L: [16, 39.5], M: [10, 41], N: [5, 39], O: [0, 42], P: [-5, 46], q: [4, 50], r: [9, 52], s: [14, 51], t: [20, 52.5], u: [27, 51], v: [31, 47], w: [25, 46],
  x: [19, 47], y: [13, 46.5], z: [7, 46],
  a: [-14, 52], b: [-10, 56], c: [-7, 53], d: [-9, 49.5], e: [-13, 49], f: [29, 34], g: [34, 36], h: [33, 33],
};

/** The corners around each country and each state of the large one in the east, and what the samples say about it. */
const COUNTRIES: [key: string, name: string, around: string, state: RegionState][] = [
  ['alderland', 'Alderland', 'stxy', 'current'],
  ['northmere', 'Northmere', 'CDsr', 'current'],
  ['fairholm', 'Fairholm', 'DEts', 'running'],
  ['westmark', 'Westmark', 'ABCrq', 'available'],
  ['corvane', 'Corvane', 'PAqzO', 'available'],
  ['solmere', 'Solmere', 'OzMN', 'available'],
  ['tarvia', 'Tarvia', 'zyLM', 'attention'],
  ['brackenia', 'Brackenia', 'yxKL', 'available'],
  ['middlemoor', 'Middlemoor', 'qrsyz', 'current'],
  ['gullholm', 'Gullholm', 'abcde', 'available'],
  ['saltholm', 'Saltholm', 'fgh', 'available'],
];
const STATES: typeof COUNTRIES = [
  ['quill-north', 'North Quill', 'EFut', 'current'],
  ['quill-coast', 'Quill Coast', 'FGvu', 'waiting'],
  ['quill-east', 'East Quill', 'GHv', 'available'],
  ['quill-plains', 'Quill Plains', 'tuwx', 'available'],
  ['quill-lakes', 'Quill Lakes', 'uvw', 'available'],
  ['quill-south', 'South Quill', 'wvHI', 'available'],
  ['quill-bay', 'Quill Bay', 'xwIJK', 'available'],
];

/** The same line between two corners from both sides, as rugged as a coast. */
function line(from: string, to: string): Position[] {
  if (from > to) return line(to, from).reverse();
  let seed = from.charCodeAt(0) * 131 + to.charCodeAt(0);
  const random = () => (seed = (seed * 16_807 + 11) % 2_147_483_647) / 2_147_483_647 - 0.5;
  for (let i = 0; i < 5; i++) random();
  const between = ([x1, y1]: Position, [x2, y2]: Position, depth: number): Position[] => {
    if (!depth) return [];
    const away = random() * 0.34;
    const middle = [(x1! + x2!) / 2 + (y2! - y1!) * away, (y1! + y2!) / 2 - (x2! - x1!) * away * 0.6];
    return [...between([x1!, y1!], middle, depth - 1), middle, ...between(middle, [x2!, y2!], depth - 1)];
  };
  return [CORNERS[from]!, ...between(CORNERS[from]!, CORNERS[to]!, 5), CORNERS[to]!];
}

const ring = (around: string): Position[] => {
  const corners = [...around];
  return [...corners.flatMap((corner, i) => line(corner, corners[(i + 1) % corners.length]!).slice(0, -1)), CORNERS[corners[0]!]!];
};

/** All water around the land. */
export const sea: Feature<Polygon> = {
  type: 'Feature',
  properties: { class: 'ocean' },
  geometry: { type: 'Polygon', coordinates: [[[-179.9, -84], [179.9, -84], [179.9, 84], [-179.9, 84], [-179.9, -84]], ...['ABCDEFGHIJKLMNOP', 'abcde', 'fgh'].map(ring)] },
};

/** The lines between the countries. */
export const borders: Feature[] = COUNTRIES.flatMap(([, , around]) => [...around].map((from, i) => [from, around[(i + 1) % around.length]!] as const))
  .filter(([from, to]) => from < to && /[a-z]/.test(from + to) && !/[a-h]/.test(from + to))
  .map(([from, to]) => ({ type: 'Feature', properties: { admin_level: 2, maritime: 0 }, geometry: { type: 'LineString', coordinates: line(from, to) } }));

const shape = (key: string, coordinates: Position[][]): Feature<Polygon | MultiPolygon, { key: string }> => ({ type: 'Feature', properties: { key }, geometry: { type: 'Polygon', coordinates } });

export const shapes = (once: { key: string; bounds: readonly [number, number, number, number] }): RegionShapes => {
  const [west, south, east, north] = once.bounds;
  return {
    type: 'FeatureCollection',
    features: [
      ...[...COUNTRIES, ...STATES].map(([key, , around]) => shape(key, [ring(around)])),
      shape(once.key, [[[west, south], [east, south], [east, north], [west, north], [west, south]]]),
    ],
  };
};

const DAY = 86_400_000;

/** The samples of the regions, as they are at a moment. */
export function regionsAt(now: Date, chosenBy: string): RegionInfo[] {
  const at = (days: number) => new Date(now.getTime() + days * DAY).toISOString();
  const fresh = (source: string, records: number, age: number, every: number) => ({ source, state: 'current' as const, records, release: at(-age).slice(0, 10), retrievedAt: at(-age), dueAt: at(every - age) });
  const sources = (state: RegionState, size: number): RegionInfo['sources'] => {
    const all = [fresh('overture', size * 1_911, 9, 30), fresh('osm', size * 1_047, 3, 14), fresh('wikidata', size * 31, 40, 90)];
    switch (state) {
      case 'available':
        return [];
      case 'running':
        return [all[0]!, { source: 'osm', state: 'running' }, { source: 'wikidata', state: 'waiting' }];
      case 'waiting':
        return ['overture', 'osm', 'wikidata'].map((source) => ({ source, state: 'waiting' }));
      case 'attention':
        return [{ ...all[0]!, state: 'review', batch: 13 }, all[1]!, { source: 'wikidata', state: 'failed', failure: 'The source did not answer.', dueAt: at(0.25) }];
      default:
        return all;
    }
  };
  return [...COUNTRIES.map((country) => ({ country, part: false })), ...STATES.map((country) => ({ country, part: true }))].map(({ country: [key, name, , state], part }, i) => {
    const on = state !== 'available';
    return { key, name, countries: [], part, offered: true, on, ...(on && { chosenBy, chosenAt: at(-41) }), state, sources: sources(state, 40 + i * 17) };
  });
}
