<script setup lang="ts">
/** The world with what is known of its regions. A click chooses one. The list next to it has the same for the keyboard. */
import { type GeoJSONSource, LngLatBounds, type Map as Chart } from 'maplibre-gl';
import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import type { RegionInfo, RegionShapes } from '../api/contracts';
import { useText } from '../i18n';
import { openChart } from '../map/open-chart';
import { only, regionStyle, regionTone } from '../map/region-style';
import { currentTones } from '../map/tones';
import { dark } from '../preferences';
import { regionTitle } from '../regions';
import { session } from '../session';
import MapZoom from './MapZoom.vue';
import StateMessage from './StateMessage.vue';

const props = defineProps<{ regions: RegionInfo[]; shapes: RegionShapes }>();
const selected = defineModel<string | null>('selected', { required: true });

const { t, language } = useText();
const box = useTemplateRef('box');
const failed = ref(false);
const pointed = ref<string | null>(null);
let map: Chart | undefined;

const known = computed(() => new Map(props.regions.map((region) => [region.key, region])));
const pointedName = computed(() => {
  const region = known.value.get(pointed.value ?? '');
  return region && { title: regionTitle(region, language.value), state: t(`regions.state.${region.state}`) };
});

/** What was imported once lies on top: it can be a city within a country. */
const features = computed<RegionShapes>(() => ({
  type: 'FeatureCollection',
  features: props.shapes.features
    .map((shape) => ({ shape, region: known.value.get(shape.properties.key) }))
    .sort((a, b) => Number(!a.region?.offered) - Number(!b.region?.offered))
    .map(({ shape, region }) => ({ ...shape, properties: { key: shape.properties.key, tone: (region && regionTone[region.state]) ?? 'none' } })),
}));

const draw = () => map?.getSource<GeoJSONSource>('regions')?.setData(features.value);

function boundsOf(...keys: string[]): LngLatBounds {
  const bounds = new LngLatBounds();
  for (const { properties, geometry } of props.shapes.features) {
    if (!keys.includes(properties.key)) continue;
    const polygons = geometry.type === 'Polygon' ? [geometry.coordinates] : geometry.coordinates;
    // Far islands would make a country too small to see. Its largest piece is what people look for.
    const size = (ring: number[][]) => Math.abs(ring.reduce((sum, [x, y], i) => sum + x! * ring[(i + 1) % ring.length]![1]! - y! * ring[(i + 1) % ring.length]![0]!, 0));
    const largest = polygons.map((rings) => rings[0]!).sort((a, b) => size(b) - size(a))[0];
    for (const [lon, lat] of largest ?? []) bounds.extend([lon!, lat!]);
  }
  return bounds;
}

const PADDING = 60;
/** Close enough for the smallest country. */
const CLOSEST = 8;

function start(): { bounds: LngLatBounds; fitBoundsOptions: object } | { center: [number, number]; zoom: number } {
  const bounds = selected.value ? boundsOf(selected.value) : boundsOf(...props.regions.filter((region) => region.state !== 'available').map((region) => region.key));
  return bounds.isEmpty() ? { center: [12, 30], zoom: 1.6 } : { bounds, fitBoundsOptions: { padding: PADDING, maxZoom: selected.value ? CLOSEST : 4 } };
}

const style = () => regionStyle(session.me!.map, currentTones(), language.value, selected.value, pointed.value);

function regionAt(point: { x: number; y: number }): string | null {
  const [hit] = map!.getLayer('regions') ? map!.queryRenderedFeatures([point.x, point.y], { layers: ['regions'] }) : [];
  return hit ? String(hit.properties.key) : null;
}

onMounted(() => {
  map = openChart(t, { container: box.value!, style: style(), ...start(), maxZoom: 10 });
  if (!map) {
    failed.value = true;
    return;
  }
  const chart = map;
  // Also after it got other colours.
  chart.on('style.load', draw);
  chart.on('click', (event) => (selected.value = regionAt(event.point)));
  chart.on('mousemove', (event) => {
    pointed.value = regionAt(event.point);
    chart.getCanvas().style.cursor = pointed.value ? 'pointer' : '';
  });
  chart.on('mouseout', () => (pointed.value = null));
});
onBeforeUnmount(() => {
  map?.remove();
  map = undefined;
});

watch(features, draw);
watch(pointed, (key) => map?.getLayer('region-pointed') && map.setFilter('region-pointed', only(key)));
watch(selected, (key) => {
  for (const layer of ['region-selected', 'region-edge']) if (map?.getLayer(layer)) map.setFilter(layer, only(key));
});
watch([dark, language], () => {
  // After the page has its other colours.
  requestAnimationFrame(() => map?.setStyle(style(), { diff: false }));
});

defineExpose({
  /** Goes to a region. */
  show(key: string) {
    const bounds = boundsOf(key);
    if (!bounds.isEmpty()) map?.fitBounds(bounds, { padding: PADDING, maxZoom: CLOSEST, duration: 700 });
  },
});
</script>

<template>
  <section class="map" :aria-label="t('regions.map')">
    <StateMessage v-if="failed" icon="map" :title="t('map.failed.title')" :text="t('map.failed.text')" />
    <template v-else>
      <div ref="box" class="box" />
      <p v-if="pointedName" class="name" aria-hidden="true"><strong>{{ pointedName.title }}</strong> {{ pointedName.state }}</p>
      <ul class="legend">
        <li v-for="state in ['current', 'running', 'attention', 'imported'] as const" :key="state"><span class="swatch" :class="state" />{{ t(`regions.state.${state}`) }}</li>
      </ul>
      <MapZoom @zoom="(by) => map?.easeTo({ zoom: map.getZoom() + by, duration: 250 })" />
    </template>
  </section>
</template>

<style scoped>
.map {
  position: relative;
  isolation: isolate;
  height: 100%;
  background: var(--chart-water);
}

.box {
  height: 100%;
}

.name,
.legend {
  position: absolute;
  z-index: 2;
  left: 12px;
  padding: 6px 12px;
  border-radius: var(--coar-radius-s);
  background: var(--chart-paper);
  box-shadow: 0 1px 5px rgb(27 42 74 / 22%);
  color: var(--coar-text-neutral-secondary);
  font-size: 14px;
  pointer-events: none;
}

.name {
  top: 12px;
}

.name strong {
  margin-right: 6px;
  color: var(--coar-text-neutral-primary);
}

.legend {
  bottom: 12px;
  display: grid;
  gap: 2px;
}

.legend li {
  display: flex;
  align-items: center;
  gap: 8px;
}

.swatch {
  width: 12px;
  height: 12px;
  border-radius: 3px;
}

.current {
  background: var(--chart-region-current);
}

.running {
  background: var(--chart-region-running);
}

.attention {
  background: var(--chart-region-attention);
}

.imported {
  background: var(--chart-region-imported);
}

/* A finger points at nothing, and the map is small there. */
@media (max-width: 900px) {
  .legend {
    display: none;
  }
}
</style>
