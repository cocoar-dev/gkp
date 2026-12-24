<script setup lang="ts">
/**
 * The chart with the places. `CoarMap` shows a given list of points on a finished map. This one is drawn in the colours
 * of the app, has the visible area as a filter of the search, and takes a click as the position of a place.
 */
import { CoarButton } from '@cocoar/vue-ui';
import type { FeatureCollection } from 'geojson';
import { AttributionControl, type GeoJSONSource, LngLatBounds, type LngLatBoundsLike, Map as Chart, Marker, type PointLike, setWorkerUrl } from 'maplibre-gl';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import 'maplibre-gl/dist/maplibre-gl.css';
import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import type { Position } from '../api/contracts';
import { type Bounds, clampBounds } from '../domain/search';
import { useText } from '../i18n';
import { categorySign } from '../icons';
import { PLACE_LAYERS, chartStyle, notMarked } from '../map/chart-style';
import { type MarkState, RATIO, drawMark, markName } from '../map/marks';
import { currentTones } from '../map/tones';
import { storeView, storedView } from '../map/view';
import { dark } from '../preferences';
import { covered as regionAt } from '../regions';
import { session } from '../session';
import StateMessage from './StateMessage.vue';

export interface MapPlace {
  id: string;
  name: string;
  category: string;
  position: Position;
  /** Filled when it is open at the moment of the question. */
  open?: boolean;
  /** Drawn less prominently. */
  faded?: boolean;
  /** Replaces the sign and the name, to tell candidates apart. */
  label?: string;
}

const props = defineProps<{
  places: MapPlace[];
  selected?: string | null;
  highlighted?: string | null;
  picking?: boolean;
  /** Shows the surroundings of this position. Without it the map starts where the user left the last one. */
  around?: Position;
  /** Part of a page that scrolls: the map leaves the wheel and a single finger to the page. */
  embedded?: boolean;
  /** Pixels on the left that something covers. */
  covered?: number;
}>();
const emit = defineEmits<{
  select: [id: string];
  hover: [id: string | null];
  /** `byUser` is false when the app itself moved the map. */
  moved: [bounds: Bounds, byUser: boolean];
}>();
/** Only while `picking`: the position a click sets. */
const picked = defineModel<Position | null>('picked', { default: null });

const { t, counted, language } = useText();
const box = useTemplateRef('box');
const failed = ref(false);
let map: Chart | undefined;
let tone = currentTones();
let flare: Marker | undefined;
let pin: Marker | undefined;
let letters: { id: string; marker: Marker }[] = [];

setWorkerUrl(workerUrl);

/** The place under the pointer. Its name is there already, unless it is only a dot. */
const pointed = ref<{ id: string; named: boolean } | null>(null);
const marked = computed(() => (props.highlighted && !(pointed.value?.id === props.highlighted && pointed.value.named) ? props.highlighted : (props.selected ?? null)));

// The places

const state = (place: MapPlace): MarkState => (place.faded ? 'faded' : place.open ? 'open' : 'quiet');

const features = computed<FeatureCollection>(() => ({
  type: 'FeatureCollection',
  features: props.places
    .filter((place) => !place.label)
    .map((place, rank) => ({
      type: 'Feature',
      // The best results come first and get the room for their names.
      properties: { id: place.id, rank, dot: markName(state(place)), plate: markName(state(place), categorySign(place.category), place.name) },
      geometry: { type: 'Point', coordinates: [place.position.lon, place.position.lat] },
    })),
}));

function drawPlaces(): void {
  if (!map) return;
  const source = map.getSource<GeoJSONSource>('places');
  if (source) {
    source.setData(features.value);
    const needed = new Set(features.value.features.flatMap((f) => [f.properties!.dot as string, f.properties!.plate as string]));
    for (const image of map.listImages()) if (!needed.has(image)) map.removeImage(image);
  }
  for (const { marker } of letters) marker.remove();
  letters = props.places
    .filter((place) => place.label)
    .map((place) => {
      const element = document.createElement('button');
      // The list next to the map has the same places for the keyboard.
      element.tabIndex = -1;
      element.type = 'button';
      element.className = 'chart-letter';
      element.textContent = place.label!;
      element.title = place.name;
      element.addEventListener('click', () => emit('select', place.id));
      element.addEventListener('mouseenter', () => emit('hover', place.id));
      element.addEventListener('mouseleave', () => emit('hover', null));
      return { id: place.id, marker: new Marker({ element }).setLngLat([place.position.lon, place.position.lat]).addTo(map!) };
    });
  mark();
}

/** The flare of a light on a sea chart says "here". */
function mark(): void {
  flare?.remove();
  flare = undefined;
  if (!map) return;
  for (const { id, marker } of letters) {
    marker.getElement().classList.toggle('is-selected', id === props.selected);
    marker.getElement().classList.toggle('is-highlighted', id === props.highlighted);
  }
  if (map.getLayer('plates')) map.setFilter('plates', notMarked(marked.value));
  const place = props.places.find((p) => p.id === marked.value && !p.label);
  if (!place) return;
  // Built from nodes: the names are data of others and must not become markup.
  const element = document.createElement('div');
  element.className = 'chart-flare';
  element.innerHTML =
    '<svg width="58" height="58" viewBox="0 0 32 32" aria-hidden="true"><path class="flame" d="M10.5 21.5C11 13.500 16.600 4.200 24.600 3.600c3.600-.2 5 2.900 3.600 6.200C25.200 16.400 17 20.600 10.500 21.500Z"/><circle class="dot" cx="9" cy="23" r="4"/></svg><span></span>';
  // The map of a single place needs no name: the page around it has it as its title.
  if (props.around) element.querySelector('span')!.remove();
  else element.querySelector('span')!.textContent = place.name;
  flare = new Marker({ element, anchor: 'top-left', offset: [-16.3, -41.7] }).setLngLat([place.position.lon, place.position.lat]).addTo(map);
}

/** The place at a point of the map. A finger is less exact than a pointer. */
function placeAt({ x, y }: { x: number; y: number }, reach = 0): { id: string; named: boolean } | null {
  const area: [PointLike, PointLike] = [[x - reach, y - reach], [x + reach, y + reach]];
  const layers = PLACE_LAYERS.filter((layer) => map!.getLayer(layer));
  const [hit] = layers.length ? map!.queryRenderedFeatures(area, { layers }) : [];
  return hit ? { id: String(hit.properties.id), named: hit.layer.id === 'plates' } : null;
}

function point(next: { id: string; named: boolean } | null): void {
  if (next?.id === pointed.value?.id) return;
  pointed.value = next;
  map!.getCanvas().style.cursor = next ? 'pointer' : '';
  emit('hover', next?.id ?? null);
}

// Picking a position

function drawPin(): void {
  pin?.remove();
  pin = undefined;
  if (!map || !props.picking || !picked.value) return;
  const element = document.createElement('span');
  element.className = 'chart-pin';
  element.title = t('map.pick');
  pin = new Marker({ element, anchor: 'bottom', draggable: true }).setLngLat([picked.value.lon, picked.value.lat]).addTo(map);
  pin.on('dragend', () => pick(pin!.getLngLat()));
}

function pick(at: { wrap(): { lat: number; lng: number } }): void {
  const { lat, lng } = at.wrap();
  // Six digits are about ten centimetres.
  picked.value = { lat: Number(lat.toFixed(6)), lon: Number(lng.toFixed(6)) };
}

// The view

function area(): Bounds {
  if (!map) return regionAt()?.bounds ?? [-180, -60, 180, 75];
  const bounds = map.getBounds();
  return clampBounds([bounds.getWest(), bounds.getSouth(), bounds.getEast(), bounds.getNorth()]);
}

/** The middle of what nothing covers. */
function center(): Position | null {
  if (!map) return null;
  const { lat, lng } = map.getCenter().wrap();
  return { lat, lon: lng };
}

const corners = ([west, south, east, north]: Bounds): LngLatBoundsLike => [[west, south], [east, north]];

function start(): { center: [number, number]; zoom: number } | { bounds: LngLatBoundsLike } {
  if (props.around) return { center: [props.around.lon, props.around.lat], zoom: 15.4 };
  const view = storedView();
  if (view) return { center: [view.center.lon, view.center.lat], zoom: view.zoom };
  const region = regionAt();
  return region ? { bounds: corners(region.bounds) } : { center: [12, 48.5], zoom: 4 };
}

const style = () => chartStyle(session.me!.map, tone, language.value, features.value, marked.value);

function zoom(by: 1 | -1): void {
  map?.easeTo({ zoom: map.getZoom() + by, duration: 250 }, { byUser: true });
}

onMounted(() => {
  try {
    map = new Chart({
      container: box.value!,
      style: style(),
      ...start(),
      minZoom: 1.5,
      maxZoom: 19,
      attributionControl: false,
      dragRotate: false,
      pitchWithRotate: false,
      touchPitch: false,
      cooperativeGestures: props.embedded,
      fadeDuration: 150,
      locale: {
        'Map.Title': t('map.title'),
        'CooperativeGesturesHandler.WindowsHelpText': t('map.wheel', { key: t('map.ctrl') }),
        'CooperativeGesturesHandler.MacHelpText': t('map.wheel', { key: '⌘' }),
        'CooperativeGesturesHandler.MobileHelpText': t('map.fingers'),
      },
    });
  } catch {
    // Without WebGL there is no map. The lists next to it still have everything.
    failed.value = true;
    return;
  }
  const chart = map;
  chart.touchZoomRotate.disableRotation();
  chart.keyboard.disableRotation();
  // On a phone the same thing lies below the map.
  if (props.covered && box.value!.clientWidth > 2 * props.covered) chart.setPadding({ left: props.covered, top: 0, right: 0, bottom: 0 });
  chart.addControl(new AttributionControl({ compact: false }), 'bottom-right');
  // The chart asks for a sign when it needs it, also after it got other colours.
  chart.setMissingStyleImageResolver(async (image) => {
    const drawn = await drawMark(image, tone);
    if (map && !chart.hasImage(image)) chart.addImage(image, drawn, { pixelRatio: RATIO });
  });
  chart.on('moveend', (event) => {
    // A look at a single place does not move the map of the search.
    if (!props.around && !props.picking) storeView({ center: center()!, zoom: chart.getZoom() });
    emit('moved', area(), !!event.originalEvent || 'byUser' in event);
  });
  chart.on('click', (event) => {
    if (props.picking) return pick(event.lngLat);
    const place = placeAt(event.point, matchMedia('(pointer: coarse)').matches ? 10 : 0);
    if (place) emit('select', place.id);
  });
  chart.on('mousemove', (event) => props.picking || point(placeAt(event.point)));
  chart.on('mouseout', () => props.picking || point(null));
  drawPlaces();
  drawPin();
});
onBeforeUnmount(() => {
  map?.remove();
  map = undefined;
});

watch(features, drawPlaces);
watch([marked, () => props.selected, () => props.highlighted], mark);
watch([picked, () => props.picking], drawPin);
watch([dark, language], () => {
  // After the page has its other colours.
  requestAnimationFrame(() => {
    tone = currentTones();
    map?.setStyle(style(), { diff: false });
  });
});

defineExpose({
  area,
  center,
  /** Shows all positions, or the whole area. */
  fit(target: Position[] | Bounds) {
    if (typeof target[0] === 'number') {
      map?.fitBounds(corners(target as Bounds), { animate: false });
      return;
    }
    const bounds = new LngLatBounds();
    for (const { lat, lon } of target as Position[]) bounds.extend([lon, lat]);
    if (!bounds.isEmpty()) map?.fitBounds(bounds, { animate: false, padding: { top: 50, bottom: 50, left: 40, right: 90 }, maxZoom: 16 });
  },
  /** Goes to a position. */
  go({ lat, lon }: Position, to = 14.5) {
    map?.jumpTo({ center: [lon, lat], zoom: to });
  },
});
</script>

<template>
  <section class="map" :class="{ 'is-picking': picking }" :aria-label="counted('map.label', places.length)">
    <StateMessage v-if="failed" icon="map-pin" :title="t('map.failed.title')" :text="t('map.failed.text')" />
    <template v-else>
      <div ref="box" class="box" />
      <div class="over"><slot /></div>
      <div class="zoom" :class="{ embedded }">
        <CoarButton variant="secondary" size="s" icon-start="plus" :aria-label="t('map.zoomIn')" @click="zoom(1)" />
        <CoarButton variant="secondary" size="s" icon-start="minus" :aria-label="t('map.zoomOut')" @click="zoom(-1)" />
      </div>
    </template>
  </section>
</template>

<style scoped>
.map {
  position: relative;
  /* The parts of the map have z-indexes of their own. They must not cover menus. */
  isolation: isolate;
  height: 100%;
  background: var(--chart-land);
}

.box {
  height: 100%;
}

.is-picking :deep(.maplibregl-canvas) {
  cursor: crosshair;
}

.map :deep(.maplibregl-canvas:focus-visible) {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
  outline-offset: calc(var(--coar-focus-width) * -1);
}

.over {
  position: absolute;
  z-index: 2;
  top: 12px;
  left: 12px;
  right: 12px;
  display: flex;
  justify-content: center;
  pointer-events: none;
}

.over > :slotted(*) {
  pointer-events: auto;
}

.zoom {
  position: absolute;
  z-index: 2;
  right: 12px;
  bottom: 32px;
  display: grid;
  gap: 6px;
}

/* A finger zooms by itself, and a small map has no room to spare. */
@media (pointer: coarse) {
  .zoom.embedded {
    display: none;
  }
}

.over > :slotted(*),
.zoom > * {
  --coar-background-neutral-secondary: var(--coar-background-neutral-primary);
  filter: drop-shadow(0 1px 3px rgb(27 42 74 / 25%));
}

.map :deep(.chart-flare) {
  z-index: 2;
  display: flex;
  pointer-events: none;
}

.map :deep(.chart-flare .flame) {
  fill: var(--chart-flare);
  transform-origin: 9px 23px;
  animation: flare 420ms cubic-bezier(0.2, 1.3, 0.4, 1);
}

.map :deep(.chart-flare .dot) {
  fill: var(--chart-ink);
  stroke: var(--chart-paper);
  stroke-width: 1.2;
}

.map :deep(.chart-flare span) {
  align-self: flex-start;
  margin: 29px 0 0 -29px;
  padding: 5px 12px 6px;
  border-radius: var(--coar-button-radius);
  background: var(--chart-paper);
  box-shadow: 0 1px 5px rgb(27 42 74 / 22%);
  color: var(--coar-text-accent-primary);
  font: 620 16px/1.1 var(--coar-font-family-title);
  white-space: nowrap;
}

@keyframes flare {
  from {
    transform: scale(0.2);
  }
}

.map :deep(.chart-letter) {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  padding: 0;
  border: 2px solid var(--chart-paper);
  border-radius: 50%;
  background: var(--chart-ink);
  box-shadow: 0 1px 4px rgb(27 42 74 / 35%);
  color: var(--chart-paper);
  font: 650 14px/1 var(--coar-font-family-body);
  cursor: pointer;
}

.map :deep(.chart-letter.is-highlighted) {
  outline: 3px solid var(--chart-flare);
}

.map :deep(.chart-letter.is-selected) {
  z-index: 1;
  background: var(--coar-background-accent-primary);
  color: var(--coar-text-on-accent);
}

.map :deep(.chart-pin) {
  width: 30px;
  height: 38px;
  cursor: grab;
}

/* A drop whose tip is on the position. */
.map :deep(.chart-pin)::before {
  display: block;
  width: 26px;
  height: 26px;
  margin: 2px;
  border: 3px solid var(--chart-paper);
  border-radius: 50% 50% 50% 0;
  background: var(--coar-background-accent-primary);
  box-shadow: 0 1px 5px rgb(27 42 74 / 45%);
  content: '';
  transform: rotate(-45deg);
}
</style>
