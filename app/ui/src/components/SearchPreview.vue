<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import { onBeforeUnmount, ref, shallowRef, watch } from 'vue';
import { api } from '../api/client';
import type { Position, SearchAnswer } from '../api/contracts';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import HitRow from './HitRow.vue';

/** The first results for a text while somebody types it. The search shows all of them. */
const props = defineProps<{
  text: string;
  /** Results near this position come first, as in the search. */
  center: () => Position | null;
}>();
defineEmits<{ all: [] }>();

const LIMIT = 5;

const { t, counted } = useText();
const { describe } = useFeedback();
/** The last answer stays until the next one is there, so that nothing flickers. */
const answer = shallowRef<SearchAnswer | null>(null);
const error = ref<unknown>(null);
let resting: ReturnType<typeof setTimeout> | undefined;
let running: AbortController | undefined;

async function look(q: string): Promise<void> {
  const mine = (running = new AbortController());
  try {
    const found = await api.search({ q, ...props.center(), at: 'now', limit: LIMIT }, mine.signal);
    if (mine.signal.aborted) return;
    answer.value = found;
    error.value = null;
  } catch (reason) {
    if (!mine.signal.aborted) error.value = reason;
  }
}

function stop(): void {
  clearTimeout(resting);
  running?.abort();
}

watch(
  () => props.text,
  (q) => {
    stop();
    resting = setTimeout(look, 200, q);
  },
  { immediate: true },
);
onBeforeUnmount(stop);
</script>

<template>
  <!-- The focus stays in the field. Some browsers give none to a clicked link, and the preview would close before the click. -->
  <div v-if="answer || error" class="preview" @mousedown.prevent>
    <p v-if="error" class="muted" role="alert">{{ describe(error) }}</p>
    <template v-else-if="answer">
      <p :class="answer.items.length ? 'visually-hidden' : 'muted'" role="status">{{ answer.items.length ? counted('search.results', answer.items.length) : t('empty.no_area.title') }}</p>
      <template v-if="answer.items.length">
        <ul :aria-label="t('search.list')">
          <li v-for="place in answer.items" :key="place.id">
            <HitRow :place="place" :to="{ name: 'place', params: { id: place.id } }" compact />
          </li>
        </ul>
        <CoarButton size="s" variant="ghost" icon-end="arrow-right" type="button" @click="$emit('all')">{{ t('home.all') }}</CoarButton>
      </template>
    </template>
  </div>
</template>

<style scoped>
.preview {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  justify-items: start;
  gap: 4px;
  padding: 6px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
  box-shadow: var(--coar-shadow-l);
}

ul {
  width: 100%;
}

p.muted {
  padding: 10px;
}
</style>
