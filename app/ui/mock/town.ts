import { GeoJSONVT } from '@maplibre/geojson-vt';
import { fromGeojsonVt } from '@maplibre/vt-pbf';
import type { Feature, FeatureCollection, Position } from 'geojson';
import { borders, sea } from './world';

// An invented town as vector tiles, so that the map has streets without a tile server. It has no names, so it needs no letters.

const CENTER = { lat: 48.205, lon: 16.363 };
const HALF = 26;

/** Bends the grid of streets a little. `x` and `y` count blocks from the middle. */
const at = (x: number, y: number): Position => [
  CENTER.lon + (x + 0.35 * Math.sin(y * 0.7) + 0.2 * Math.sin(x * 1.9)) * 0.0024,
  CENTER.lat + (y + 0.3 * Math.sin(x * 0.6) + 0.15 * Math.cos(y * 2.3)) * 0.0014,
];
const range = (from: number, until: number, step = 1) => Array.from({ length: Math.floor((until - from) / step) + 1 }, (_, i) => from + i * step);
const way = (kind: string, points: Position[]): Feature => ({ type: 'Feature', properties: { class: kind }, geometry: { type: 'LineString', coordinates: points } });
const area = (kind: string, points: Position[]): Feature => ({ type: 'Feature', properties: { class: kind }, geometry: { type: 'Polygon', coordinates: [[...points, points[0]!]] } });
const block = (x: number, y: number, width = 1, height = 1, gap = 0.12) => [
  at(x + gap, y + gap),
  at(x + width - gap, y + gap),
  at(x + width - gap, y + height - gap),
  at(x + gap, y + height - gap),
];

/** The river comes from the north west and leaves in the south east. */
const river = (x: number) => -9 - 0.12 * x + 2.2 * Math.sin(x * 0.22);
const parks: [x: number, y: number, width: number, height: number][] = [[-4, 5, 4, 3], [4, -13, 5, 3], [-14, 1, 3, 4], [11, 4, 4, 5], [-26, -17, 7, 6], [1, -2, 1, 1]];
const inPark = (x: number, y: number) => parks.some(([px, py, width, height]) => x >= px && x < px + width && y >= py && y < py + height);
const inRiver = (x: number, y: number) => Math.abs(y + 0.5 - river(x + 0.5)) < 2;

const layers: Record<string, Feature[]> = {
  boundary: borders,
  water: [sea, area('river', [...range(-60, 60).map((x) => at(x, river(x) + 0.9)), ...range(-60, 60).reverse().map((x) => at(x, river(x) - 0.9))])],
  park: parks.map(([x, y, width, height]) => area('park', block(x, y, width, height, 0.05))),
  transportation: range(-HALF, HALF).flatMap((i) => {
    const kind = i % 13 === 0 ? 'primary' : i % 5 === 0 ? 'secondary' : 'minor';
    const pieces = (point: (j: number) => [number, number]) =>
      range(-HALF, HALF - 1)
        .filter((j) => kind !== 'minor' || !(inPark(...point(j)) || inRiver(...point(j))))
        .map((j) => way(kind, [0, 0.25, 0.5, 0.75, 1].map((part) => at(...point(j + part)))));
    return [...pieces((j) => [i, j]), ...pieces((j) => [j, i])];
  }),
  building: range(-HALF, HALF - 1).flatMap((x) =>
    range(-HALF, HALF - 1)
      .filter((y) => !inPark(x, y) && !inRiver(x, y))
      .flatMap((y) => {
        const cut = 0.35 + (((x * 7 + y * 13) % 5) + 5) % 5 * 0.08;
        return [area('house', block(x, y, cut, 1, 0.09)), area('house', block(x + cut, y, 1 - cut, 0.55, 0.09)), area('house', block(x + cut, y + 0.5, 1 - cut, 0.5, 0.09))];
      }),
  ),
};

const MAX_ZOOM = 14;
const indexes = Object.entries(layers).map(([name, features]) => {
  const data: FeatureCollection = { type: 'FeatureCollection', features };
  return [name, new GeoJSONVT(data, { maxZoom: MAX_ZOOM, tolerance: 2 })] as const;
});

export function tile(z: number, x: number, y: number): Uint8Array {
  const found = indexes.flatMap(([name, index]) => {
    const part = index.getTile(z, x, y);
    return part ? [[name, part] as const] : [];
  });
  return fromGeojsonVt(Object.fromEntries(found), { version: 2, extent: 4096 });
}

/** Describes the tiles as a tile server does. Its addresses have to be whole ones. */
export const description = (origin: string) => ({
  tilejson: '3.0.0',
  tiles: [`${origin}/mock-map/{z}/{x}/{y}.pbf`],
  minzoom: 0,
  maxzoom: MAX_ZOOM,
  attribution: 'Sample map',
});
