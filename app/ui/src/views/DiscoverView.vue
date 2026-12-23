<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import HitRow from '../components/HitRow.vue';
import PlaceMap, { type MapPlace } from '../components/PlaceMap.vue';
import ResultsPanel from '../components/ResultsPanel.vue';
import SplitLayout from '../components/SplitLayout.vue';
import { type Bounds, fromQuery, toQuery } from '../domain/search';
import { useText } from '../i18n';
import { places, results, search, toMap } from '../search-session';

const route = useRoute();
const router = useRouter();
const { t } = useText();
const map = useTemplateRef('map');
/** The area of the map after the user moved it away from the searched one. */
const movedTo = ref<Bounds | null>(null);
const mapShown = ref(false);
/** The place somebody touched on the map. A finger cannot point at it to see its name first. */
const touched = ref<string | null>(null);

const state = computed(() => fromQuery(route.query));
const markers = computed<MapPlace[]>(() => places.value.map(toMap));
const card = computed(() => places.value.find((p) => p.id === touched.value));

function searchHere(area = movedTo.value): void {
  void router.replace({ query: toQuery({ ...state.value, area, near: null }) });
}

let last = '';

async function run(again = false): Promise<void> {
  const { q, area, near } = state.value;
  const visible = map.value!.area();
  // Without a text the question is what there is to see here.
  if (!q.trim() && !area && !near) return searchHere(visible);
  const question = JSON.stringify(toQuery(state.value));
  if (question === last && !again) return;
  if (question !== last && area && area.join() !== visible.join() && area.join() !== movedTo.value?.join()) map.value!.fit(area);
  last = question;
  movedTo.value = null;
  touched.value = null;
  const [west, south, east, north] = visible;
  const isNew = await search(state.value, { lat: (south + north) / 2, lon: (west + east) / 2 }, again);
  if (isNew && !again && !area && places.value.length) {
    const certain = places.value.filter((p) => !p.positionDoubtful);
    map.value?.fit((certain.length ? certain : places.value).map((p) => p.position));
  }
}

onMounted(() => run());
watch(state, () => route.name === 'discover' && run());
onBeforeUnmount(() => (results.highlighted = null));

const placeAt = (id: string) => ({ name: 'place', params: { id }, query: route.query });

function choose(id: string): void {
  if (matchMedia('(hover: hover)').matches || touched.value === id) return void router.push(placeAt(id));
  touched.value = id;
}
</script>

<template>
  <SplitLayout v-model:map-shown="mapShown" flip>
    <ResultsPanel @changed="run(true)" />
    <template #map>
      <PlaceMap
        ref="map"
        :places="markers"
        :selected="touched"
        :highlighted="results.highlighted"
        @select="choose"
        @hover="results.highlighted = $event"
        @moved="(area, byUser) => byUser && (movedTo = area)"
      >
        <CoarButton v-if="movedTo" variant="secondary" size="s" icon-start="search" @click="searchHere()">{{ t('search.here') }}</CoarButton>
      </PlaceMap>
      <HitRow v-if="card" class="card" :place="card" :to="placeAt(card.id)" :moment="!!state.at" :walk="!!state.near" />
    </template>
  </SplitLayout>
</template>

<style scoped>
.card {
  position: absolute;
  z-index: 2;
  right: 12px;
  bottom: 76px;
  left: 12px;
  background: var(--coar-background-neutral-primary);
  box-shadow: var(--coar-shadow-l);
}
</style>
