<script setup lang="ts">
/**
 * The map of the catalog. `CoarMap` shows a given list of points. This view needs more: the visible area
 * as a filter of the search, a click as the position of a place, and tiles from the settings of the platform.
 */
import L from 'leaflet';
import 'leaflet/dist/leaflet.css';
import { onBeforeUnmount, onMounted, useTemplateRef, watch } from 'vue';
import type { Position } from '../api/contracts';
import { type Bounds, clampBounds } from '../domain/search';
import { useText } from '../i18n';
import { categoryOf, session } from '../session';

export interface MapPlace {
  id: string;
  name: string;
  category: string;
  position: Position;
  /** Drawn less prominently. */
  faded?: boolean;
  /** Replaces the symbol of the category, to tell candidates apart. */
  label?: string;
}

const props = defineProps<{ places: MapPlace[]; selected?: string | null; highlighted?: string | null; picking?: boolean }>();
const emit = defineEmits<{
  select: [id: string];
  hover: [id: string | null];
  /** `byUser` is false when the app itself moved the map. */
  moved: [bounds: Bounds, byUser: boolean];
}>();
/** Only while `picking`: the position a click sets. */
const picked = defineModel<Position | null>('picked', { default: null });

const { t, language } = useText();
const box = useTemplateRef('box');
const markers = new Map<string, L.Marker>();
let map: L.Map | undefined;
let pin: L.Marker | undefined;
let zoomControl: L.Control.Zoom | undefined;
let resize: ResizeObserver | undefined;
let programmatic = false;

const STORED = 'gkp.map';
/** From this zoom on the map shows a town and not half a country. */
const TOWN = 9;

function area(): Bounds {
  const bounds = map!.getBounds();
  return clampBounds([bounds.getWest(), bounds.getSouth(), bounds.getEast(), bounds.getNorth()]);
}

/** Moves the map without reporting it as a wish of the user. */
function move(action: () => void): void {
  programmatic = true;
  action();
  programmatic = false;
}

// Built from nodes: the names are data of others and must not become markup.
function symbol(place: MapPlace): HTMLElement {
  const { category, group } = categoryOf(place.category);
  const element = document.createElement('span');
  element.className = 'gkp-marker';
  element.classList.toggle('is-selected', place.id === props.selected);
  element.classList.toggle('is-highlighted', place.id === props.highlighted);
  element.classList.toggle('is-faded', !!place.faded);
  if (group) element.style.setProperty('--group', group.color);
  element.textContent = place.label ?? category?.emoji ?? '📍';
  return element;
}

function text(content: string): HTMLElement {
  const element = document.createElement('span');
  element.textContent = content;
  return element;
}

const icon = (html: HTMLElement) => L.divIcon({ html, className: '', iconSize: [30, 30] });

function drawPlaces(): void {
  if (!map) return;
  for (const marker of markers.values()) marker.remove();
  markers.clear();
  props.places.forEach((place, index) => {
    // The list next to the map has the same places for the keyboard. The best results lie on top.
    const marker = L.marker([place.position.lat, place.position.lon], { icon: icon(symbol(place)), keyboard: false, zIndexOffset: -index * 10 })
      .bindTooltip(text(place.name), { direction: 'top', offset: [0, -14] })
      .on('click', () => emit('select', place.id))
      .on('mouseover', () => emit('hover', place.id))
      .on('mouseout', () => emit('hover', null))
      .addTo(map!);
    markers.set(place.id, marker);
  });
  mark();
}

function mark(): void {
  for (const place of props.places) {
    const marker = markers.get(place.id);
    const element = marker?.getElement()?.querySelector('.gkp-marker');
    const [selected, highlighted] = [place.id === props.selected, place.id === props.highlighted];
    element?.classList.toggle('is-selected', selected);
    element?.classList.toggle('is-highlighted', highlighted);
    marker?.setZIndexOffset(selected || highlighted ? 10_000 : -props.places.indexOf(place) * 10);
  }
}

function drawPin(): void {
  if (!map) return;
  pin?.remove();
  pin = undefined;
  if (!props.picking || !picked.value) return;
  const element = document.createElement('span');
  element.className = 'gkp-pin';
  pin = L.marker([picked.value.lat, picked.value.lon], { icon: L.divIcon({ html: element, className: '', iconSize: [28, 36], iconAnchor: [14, 36] }), draggable: true, zIndexOffset: 20_000, title: t('map.pick') })
    .on('dragend', () => pick(pin!.getLatLng()))
    .addTo(map);
}

function pick(at: L.LatLng): void {
  const { lat, lng } = at.wrap();
  // Six digits are about ten centimetres.
  picked.value = { lat: Number(lat.toFixed(6)), lon: Number(lng.toFixed(6)) };
}

function drawZoom(): void {
  zoomControl?.remove();
  zoomControl = L.control.zoom({ position: 'bottomright', zoomInTitle: t('map.zoomIn'), zoomOutTitle: t('map.zoomOut') }).addTo(map!);
}

function storedView(): { center: L.LatLngTuple; zoom: number } {
  try {
    const { lat, lon, zoom } = JSON.parse(localStorage.getItem(STORED)!);
    if ([lat, lon, zoom].every(Number.isFinite)) return { center: [lat, lon], zoom };
  } catch {
    // The first visit, or something else wrote there.
  }
  return { center: [48.5, 12], zoom: 5 };
}

onMounted(() => {
  const settings = session.me!.map;
  const { center, zoom } = storedView();
  map = L.map(box.value!, { zoomControl: false, center, zoom, minZoom: 2, maxZoom: settings.maxZoom, worldCopyJump: true });
  map.attributionControl.setPrefix(false);
  L.tileLayer(settings.tileUrl, { attribution: settings.attribution, maxZoom: settings.maxZoom }).addTo(map);
  drawZoom();
  map.on('moveend', () => {
    const { lat, lng } = map!.getCenter();
    localStorage.setItem(STORED, JSON.stringify({ lat, lon: lng, zoom: map!.getZoom() }));
    emit('moved', area(), !programmatic);
  });
  map.on('click', (event) => props.picking && pick(event.latlng));
  resize = new ResizeObserver(() => move(() => map?.invalidateSize({ animate: false })));
  resize.observe(box.value!);
  drawPlaces();
  drawPin();
});
onBeforeUnmount(() => {
  resize?.disconnect();
  map?.remove();
  map = undefined;
});

watch(() => props.places, drawPlaces);
watch([() => props.selected, () => props.highlighted], mark);
watch([picked, () => props.picking], drawPin);
watch(language, () => map && drawZoom());

defineExpose({
  area: () => (map ? area() : null),
  /** Shows all positions, or the whole area. */
  fit(target: Position[] | Bounds) {
    const bounds =
      typeof target[0] === 'number'
        ? L.latLngBounds([(target as Bounds)[1], (target as Bounds)[0]], [(target as Bounds)[3], (target as Bounds)[2]])
        : L.latLngBounds((target as Position[]).map(({ lat, lon }) => [lat, lon]));
    if (!bounds.isValid()) return;
    const isArea = typeof target[0] === 'number';
    move(() => map?.fitBounds(bounds, { animate: false, padding: isArea ? [0, 0] : [40, 40], maxZoom: isArea ? undefined : 16 }));
  },
  /** Shows a position with its surroundings, and changes nothing when the map of the town has it already. */
  reveal({ lat, lon }: Position) {
    if (!map || (map.getZoom() >= TOWN && map.getBounds().pad(-0.1).contains([lat, lon]))) return;
    move(() => map!.setView([lat, lon], Math.max(map!.getZoom(), 15), { animate: false }));
  },
});
</script>

<template>
  <section class="map" :class="{ 'is-picking': picking }" :aria-label="t('map.label')">
    <div ref="box" class="box" />
    <div class="over"><slot /></div>
  </section>
</template>

<style scoped>
.map {
  position: relative;
  /* Leaflet uses z-indexes up to 1000. They must not cover menus. */
  isolation: isolate;
  height: 100%;
}

.box {
  height: 100%;
  background: var(--coar-background-neutral-secondary);
  font: inherit;
}

.is-picking .box {
  cursor: crosshair;
}

.over {
  position: absolute;
  z-index: 1000;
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

.map :deep(.gkp-marker) {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  border: 2px solid var(--group, var(--coar-text-neutral-secondary));
  border-radius: 50%;
  background: var(--coar-background-neutral-primary);
  box-shadow: 0 1px 3px rgb(0 0 0 / 25%);
  color: var(--coar-text-neutral-primary);
  font: 600 15px/1 var(--coar-font-family-body);
}

.map :deep(.gkp-marker.is-faded) {
  opacity: 0.6;
}

.map :deep(.gkp-marker.is-highlighted) {
  transform: scale(1.2);
}

/* A circle drawn around the place, in the one colour that neither a map nor a category has. */
.map :deep(.gkp-marker.is-selected) {
  transform: scale(1.2);
  box-shadow: 0 0 0 4px var(--coar-background-neutral-primary);
  outline: 4px solid var(--coar-background-accent-primary);
  outline-offset: 4px;
  opacity: 1;
}

.map :deep(.gkp-pin) {
  display: block;
  width: 28px;
  height: 28px;
  border: 3px solid var(--coar-background-neutral-primary);
  border-radius: 50% 50% 50% 0;
  background: var(--coar-background-accent-primary);
  box-shadow: 0 1px 5px rgb(0 0 0 / 45%);
  transform: rotate(-45deg);
}

.map :deep(.leaflet-tooltip) {
  border: 0;
  border-radius: 6px;
  background: var(--coar-background-neutral-primary);
  box-shadow: 0 2px 8px rgb(0 0 0 / 25%);
  color: var(--coar-text-neutral-primary);
  font-size: 12px;
}

.map :deep(.leaflet-tooltip::before) {
  border-top-color: var(--coar-background-neutral-primary);
}

.map :deep(.leaflet-bar) {
  overflow: hidden;
  border: 1px solid var(--coar-border-neutral-tertiary);
  border-radius: var(--coar-control-radius);
}

.map :deep(.leaflet-bar a) {
  width: 36px;
  height: 36px;
  border-color: var(--coar-border-neutral-tertiary);
  background: var(--coar-background-neutral-primary);
  color: var(--coar-text-neutral-primary);
  line-height: 36px;
}

.map :deep(.leaflet-control-attribution) {
  background: color-mix(in srgb, var(--coar-background-neutral-primary) 80%, transparent);
  color: var(--coar-text-neutral-secondary);
  font-size: 11px;
}

.map :deep(.leaflet-control-attribution a) {
  color: inherit;
}
</style>
