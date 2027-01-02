import type { FilterSpecification, LayerSpecification, StyleSpecification } from 'maplibre-gl';
import type { MapSettings, RegionState } from '../api/contracts';
import type { Language } from '../i18n';
import { chartStyle } from './chart-style';
import type { Tone } from './tones';

const NO_PLACES = { type: 'FeatureCollection', features: [] } as const;

/** The colour of each state that has one. What waits for its turn is on its way too. */
export const regionTone: Record<RegionState, 'current' | 'imported' | 'running' | 'attention' | null> = {
  available: null,
  imported: 'imported',
  current: 'current',
  waiting: 'running',
  running: 'running',
  attention: 'attention',
};

export const only = (key: string | null): FilterSpecification => ['==', ['get', 'key'], key ?? ''];

/**
 * The chart with the land of each region in the colour of its state. The borders reach far into the sea, so the water lies over
 * them, and the coast is the one of the chart.
 */
export function regionStyle(settings: MapSettings, tone: Tone, language: Language, selected: string | null, pointed: string | null): StyleSpecification {
  const style = chartStyle(settings, tone, language, { ...NO_PLACES, features: [] }, null);
  const color = (name: string) => tone(`region-${name}`);
  const regions: LayerSpecification[] = [
    // Everywhere, so that a click finds a region that has no colour.
    {
      id: 'regions', type: 'fill', source: 'regions',
      paint: {
        'fill-antialias': false,
        'fill-color': ['match', ['get', 'tone'], 'current', color('current'), 'imported', color('imported'), 'running', color('running'), 'attention', color('attention'), tone('land')],
        'fill-opacity': ['match', ['get', 'tone'], 'none', 0, 'imported', 0.35, 0.5],
      },
    },
    { id: 'region-pointed', type: 'fill', source: 'regions', filter: only(pointed), paint: { 'fill-antialias': false, 'fill-color': tone('ink'), 'fill-opacity': 0.1 } },
    // A region with a colour keeps it, and only gets the edge.
    { id: 'region-selected', type: 'fill', source: 'regions', filter: only(selected), paint: { 'fill-antialias': false, 'fill-color': tone('flare'), 'fill-opacity': ['match', ['get', 'tone'], 'none', 0.22, 0] } },
    { id: 'region-edge', type: 'line', source: 'regions', filter: only(selected), paint: { 'line-color': tone('flare'), 'line-width': 2.5 } },
  ];
  const water = style.layers.findIndex((layer) => layer.id === 'water');
  return { ...style, sources: { ...style.sources, regions: { type: 'geojson', data: { ...NO_PLACES, features: [] } } }, layers: [...style.layers.slice(0, water), ...regions, ...style.layers.slice(water)] };
}
