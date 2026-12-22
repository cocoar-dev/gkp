<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import { computed, nextTick, onMounted, ref, useTemplateRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import type { PlaceProfile } from '../api/contracts';
import PlaceMap, { type MapPlace } from '../components/PlaceMap.vue';
import SplitLayout from '../components/SplitLayout.vue';
import { type Bounds, fromQuery, toQuery } from '../domain/search';
import { useText } from '../i18n';
import { places, results, search } from '../search-session';

const route = useRoute();
const router = useRouter();
const { t } = useText();
const map = useTemplateRef('map');
/** The area of the map after the user moved it away from the searched one. */
const movedTo = ref<Bounds | null>(null);
/** The place the panel shows. It may be none of the results. */
const shown = ref<PlaceProfile | null>(null);

const state = computed(() => fromQuery(route.query));
const selected = computed(() => (route.name === 'place' ? (shown.value?.id ?? String(route.params.id)) : null));
const markers = computed<MapPlace[]>(() => {
  const list: MapPlace[] = places.value.map((p) => ({ ...p, faded: !!p.positionDoubtful || p.operatingStatus === 'permanently_closed' }));
  const place = selected.value && shown.value;
  return place && !list.some((p) => p.id === place.id) ? [place, ...list] : list;
});

function searchHere(area = movedTo.value): void {
  void router.replace({ query: toQuery({ ...state.value, area }) });
}

let last = '';

async function run(again = false): Promise<void> {
  const { q, area } = state.value;
  const visible = map.value!.area()!;
  if (!q.trim() && !area) {
    // Without a text the question is what there is to see here. A link to a place asks nothing.
    if (route.name === 'discover') searchHere(visible);
    return;
  }
  const question = JSON.stringify(toQuery(state.value));
  if (question === last && !again) return;
  if (question !== last && area && area.join() !== visible.join() && area.join() !== movedTo.value?.join()) map.value!.fit(area);
  last = question;
  movedTo.value = null;
  const [west, south, east, north] = visible;
  const isNew = await search(state.value, { lat: (south + north) / 2, lon: (west + east) / 2 }, again);
  if (isNew && !again && !area && places.value.length) {
    const certain = places.value.filter((p) => !p.positionDoubtful);
    map.value?.fit((certain.length ? certain : places.value).map((p) => p.position));
  }
}

onMounted(() => run());
watch([state, () => route.name], () => run());
watch(selected, (id) => {
  if (!id) shown.value = null;
});

async function show(place: PlaceProfile): Promise<void> {
  shown.value = place;
  await nextTick();
  map.value?.reveal(place.position);
}

function open(id: string): void {
  void router.push({ name: 'place', params: { id }, query: route.query });
}
</script>

<template>
  <SplitLayout>
    <RouterView v-slot="{ Component }">
      <component :is="Component" @shown="show" @changed="run(true)" />
    </RouterView>
    <template #map>
      <PlaceMap
        ref="map"
        :places="markers"
        :selected="selected"
        :highlighted="results.highlighted"
        @select="open"
        @hover="results.highlighted = $event"
        @moved="(area, byUser) => byUser && (movedTo = area)"
      >
        <CoarButton v-if="movedTo" class="here" variant="secondary" size="s" icon-start="search" @click="searchHere()">{{ t('search.here') }}</CoarButton>
      </PlaceMap>
    </template>
  </SplitLayout>
</template>

<style scoped>
.here {
  filter: drop-shadow(0 2px 4px rgb(0 0 0 / 25%));
}
</style>
