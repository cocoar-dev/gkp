import type { FeatureCollection } from 'geojson';
import type { ExpressionSpecification, FilterSpecification, LayerSpecification, StyleSpecification } from 'maplibre-gl';
import type { MapSettings } from '../api/contracts';
import type { Language } from '../i18n';
import type { Tone } from './tones';

/** The layers with the places. */
export const PLACE_LAYERS = ['plates', 'dots'] as const;

/** The names of the marked place gives way to its flare. */
export const notMarked = (id: string | null): FilterSpecification => ['!=', ['get', 'id'], id ?? ''];

const classes = (...names: string[]): FilterSpecification => ['match', ['get', 'class'], names, true, false];
const line = { layout: { 'line-cap': 'round', 'line-join': 'round' } } as const;

/** Grows with the map from zoom 12 on, and is thinner further out. */
const width = (z12: number, z16: number, z18: number): ExpressionSpecification => ['interpolate', ['exponential', 1.6], ['zoom'], 6, z12 * 0.3, 12, z12, 16, z16, 18, z18];

/**
 * The street map as a sea chart: pale land, paler water, few names, so that the places stand out. It reads tiles in the
 * schema of OpenMapTiles.
 */
export function chartStyle(settings: MapSettings, tone: Tone, language: Language, places: FeatureCollection, marked: string | null): StyleSpecification {
  const from = (layer: string) => ({ source: 'streets', 'source-layer': layer });
  const name: ExpressionSpecification = ['coalesce', ['get', `name:${language}`], ['get', 'name']];
  const words = (color: string) => ({ 'text-color': tone(color), 'text-halo-color': tone('halo'), 'text-halo-width': 1.4 });
  const regular = ['Noto Sans Regular'];
  const layers: LayerSpecification[] = [
    { id: 'land', type: 'background', paint: { 'background-color': tone('land') } },
    { id: 'blocks', type: 'fill', ...from('landuse'), filter: classes('commercial', 'retail', 'industrial', 'hospital', 'school', 'university'), paint: { 'fill-color': tone('block') } },
    { id: 'green', type: 'fill', ...from('landcover'), filter: classes('grass', 'wood'), paint: { 'fill-color': tone('park') } },
    { id: 'park', type: 'fill', ...from('park'), paint: { 'fill-color': tone('park') } },
    { id: 'water', type: 'fill', ...from('water'), paint: { 'fill-color': tone('water') } },
    { id: 'shore', type: 'line', ...from('water'), paint: { 'line-color': tone('shore'), 'line-width': ['interpolate', ['linear'], ['zoom'], 6, 0.4, 12, 1.2] } },
    { id: 'canal', type: 'line', ...from('waterway'), paint: { 'line-color': tone('water'), 'line-width': width(1.2, 3, 6) } },
    { id: 'runway', type: 'line', ...from('aeroway'), minzoom: 11, filter: classes('runway', 'taxiway'), paint: { 'line-color': tone('road'), 'line-width': width(2, 14, 40) } },
    { id: 'house', type: 'fill', ...from('building'), minzoom: 14.5, paint: { 'fill-color': tone('building'), 'fill-opacity': ['interpolate', ['linear'], ['zoom'], 14.5, 0, 15.5, 0.8] } },
    { id: 'path', type: 'line', ...from('transportation'), minzoom: 15, filter: classes('path'), paint: { 'line-color': tone('road-edge'), 'line-width': 1, 'line-dasharray': [2, 2] } },
    { id: 'edge', type: 'line', ...from('transportation'), minzoom: 13, filter: classes('primary', 'secondary', 'trunk', 'motorway', 'tertiary'), ...line, paint: { 'line-color': tone('road-edge'), 'line-width': width(2.6, 13, 30) } },
    { id: 'minor', type: 'line', ...from('transportation'), minzoom: 13, filter: classes('minor', 'service'), ...line, paint: { 'line-color': tone('road'), 'line-width': width(0.4, 5, 16) } },
    { id: 'middle', type: 'line', ...from('transportation'), minzoom: 10, filter: classes('tertiary', 'secondary'), ...line, paint: { 'line-color': tone('road'), 'line-width': width(0.9, 9, 24) } },
    { id: 'major', type: 'line', ...from('transportation'), filter: classes('primary', 'trunk', 'motorway'), ...line, paint: { 'line-color': tone('road'), 'line-width': width(1.7, 11, 28) } },
    { id: 'rail', type: 'line', ...from('transportation'), minzoom: 11, filter: classes('rail'), paint: { 'line-color': tone('rail'), 'line-width': 1, 'line-dasharray': [4, 2] } },
    { id: 'border', type: 'line', ...from('boundary'), filter: ['all', ['<=', ['get', 'admin_level'], 4], ['!=', ['get', 'maritime'], 1]], paint: { 'line-color': tone('rail'), 'line-width': ['match', ['get', 'admin_level'], 2, 1.2, 0.6], 'line-dasharray': [3, 2] } },
    { id: 'streets', type: 'symbol', ...from('transportation_name'), minzoom: 14.5, layout: { 'symbol-placement': 'line', 'text-field': name, 'text-font': regular, 'text-size': 11 }, paint: words('text') },
    { id: 'river', type: 'symbol', ...from('waterway'), filter: classes('river'), layout: { 'symbol-placement': 'line', 'symbol-spacing': 420, 'text-field': name, 'text-font': ['Noto Sans Italic'], 'text-size': 14, 'text-letter-spacing': 0.18 }, paint: { 'text-color': tone('water-text') } },
    { id: 'quarter', type: 'symbol', ...from('place'), minzoom: 11, filter: classes('suburb', 'quarter', 'neighbourhood'), layout: { 'text-field': name, 'text-font': regular, 'text-size': 11, 'text-transform': 'uppercase', 'text-letter-spacing': 0.14, 'text-max-width': 8, 'symbol-sort-key': ['get', 'rank'] }, paint: words('text') },
    { id: 'village', type: 'symbol', ...from('place'), minzoom: 10, maxzoom: 15, filter: classes('town', 'village'), layout: { 'text-field': name, 'text-font': regular, 'text-size': 12, 'symbol-sort-key': ['get', 'rank'] }, paint: words('text') },
    { id: 'city', type: 'symbol', ...from('place'), maxzoom: 12, filter: classes('city'), layout: { 'text-field': name, 'text-font': regular, 'text-size': ['interpolate', ['linear'], ['zoom'], 4, 11, 10, 17], 'symbol-sort-key': ['get', 'rank'] }, paint: words('ink') },
    { id: 'country', type: 'symbol', ...from('place'), maxzoom: 6, filter: classes('country'), layout: { 'text-field': name, 'text-font': regular, 'text-size': 13, 'text-transform': 'uppercase', 'text-letter-spacing': 0.12, 'symbol-sort-key': ['get', 'rank'] }, paint: words('text') },
    // A dot stands where a name has no room. It keeps clear of the names too: the chart stays readable, and zooming in shows the rest.
    { id: 'dots', type: 'symbol', source: 'places', layout: { 'icon-image': ['get', 'dot'], 'symbol-sort-key': ['get', 'rank'], 'icon-padding': 1 } },
    { id: 'plates', type: 'symbol', source: 'places', filter: notMarked(marked), layout: { 'icon-image': ['get', 'plate'], 'icon-anchor': 'left', 'icon-offset': [-13, 0], 'symbol-sort-key': ['get', 'rank'], 'icon-padding': 4 } },
  ];
  return {
    version: 8,
    glyphs: settings.glyphsUrl,
    sources: { streets: { type: 'vector', url: settings.tilesUrl }, places: { type: 'geojson', data: places } },
    layers,
  };
}
