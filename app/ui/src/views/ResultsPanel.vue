<script setup lang="ts">
import { CoarButton, CoarProgressBar, CoarTextInput } from '@cocoar/vue-ui';
import { computed, nextTick, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';
import CategoryFilter from '../components/CategoryFilter.vue';
import PlaceRow from '../components/PlaceRow.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import { type SearchState, emptyReason, fromQuery, toQuery } from '../domain/search';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { places, results, resultsBack } from '../search-session';

defineEmits<{ changed: [] }>();

const route = useRoute();
const router = useRouter();
const { t, counted } = useText();
const { describe } = useFeedback();
const state = computed(() => fromQuery(route.query));

function change(part: Partial<SearchState>): void {
  void router.replace({ query: toQuery({ ...state.value, ...part }) });
}

const text = ref(state.value.q);
let typing: ReturnType<typeof setTimeout> | undefined;
/** A new text asks for a place, wherever it is. */
function ask(): void {
  clearTimeout(typing);
  if (text.value.trim() !== state.value.q) change({ q: text.value, area: null });
}
watch(text, () => {
  clearTimeout(typing);
  typing = setTimeout(ask, 250);
});
watch(() => state.value.q, (q) => {
  if (q !== text.value.trim()) text.value = q;
});
onBeforeUnmount(() => {
  clearTimeout(typing);
  results.highlighted = null;
});

const reason = computed(() => (results.answer && !places.value.length ? emptyReason(results.answer) : null));

// The way to a place and back

const panel = useTemplateRef('panel');
const summary = useTemplateRef('summary');
const question = computed(() => JSON.stringify(toQuery(state.value)));
const opened = computed(() => (resultsBack.left.value?.list === question.value ? resultsBack.left.value : null));
/** The name of the opened place when it left the results in the meantime. */
const gone = ref<string | null>(null);
watch(question, () => (gone.value = null));

onBeforeRouteLeave((to) => {
  const place = to.name === 'place' && places.value.find((p) => p.id === to.params.id);
  if (place) resultsBack.leave(panel.value!, { list: question.value, id: place.id, name: place.name });
});

onMounted(async () => {
  if (!opened.value) return;
  resultsBack.scrollBack(panel.value!);
  // After a change of the place the search runs again, and only its answer says whether the place is still there.
  await nextTick();
  if (results.loading) await new Promise((resolve) => watch(() => results.loading, resolve, { once: true, flush: 'post' }));
  if (!panel.value || !opened.value || results.error || resultsBack.focusEntry(panel.value)) return;
  gone.value = opened.value.name;
  await nextTick();
  summary.value?.scrollIntoView({ block: 'end' });
  summary.value?.focus({ preventScroll: true });
});
</script>

<template>
  <div ref="panel" class="results">
    <form class="question" role="search" @submit.prevent="ask">
      <CoarTextInput v-model="text" :placeholder="t('search.placeholder')" clearable />
      <CategoryFilter :selected="state.categories" :features="state.features" :include-closed="state.includeClosed" @change="change" />
      <CoarProgressBar v-if="results.loading" class="loading" indeterminate size="s" :label="t('coar.ui.button.loading')" />
    </form>

    <div ref="summary" class="summary" tabindex="-1" aria-live="polite">
      <p v-if="gone">{{ t('search.gone', { name: gone }) }}</p>
      <template v-if="results.answer && places.length">
        <div class="row">
          <strong>{{ counted('search.results', places.length) }}</strong>
          <span v-if="state.area" class="muted">{{ t('search.area') }}</span>
          <CoarButton v-if="state.area && state.q" variant="ghost" size="xs" @click="change({ area: null })">{{ t('search.everywhere') }}</CoarButton>
        </div>
        <p v-if="results.answer.truncated" class="muted">{{ t('search.truncated', { count: places.length }) }}</p>
        <p v-if="results.answer.coverage === 'partly' || results.answer.coverage === 'none'" class="muted">{{ t(`search.${results.answer.coverage}`) }}</p>
      </template>
    </div>

    <StateMessage v-if="results.error" icon="triangle-alert" :title="t('error.title')" :text="describe(results.error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="$emit('changed')">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <StateMessage v-else-if="reason" :icon="reason === 'no_match' ? 'search' : 'circle-help'" :title="t(`empty.${reason}.title`)" :text="t(`empty.${reason}.text`)">
      <CoarButton v-if="state.categories.length || state.features.length" variant="secondary" size="s" @click="change({ categories: [], features: [] })">{{ t('search.clear') }}</CoarButton>
      <CoarButton v-if="state.area && state.q" variant="secondary" size="s" @click="change({ area: null })">{{ t('search.everywhere') }}</CoarButton>
    </StateMessage>
    <ul v-else class="rows" :aria-label="t('search.list')">
      <li v-for="place in places" :key="place.id" :class="{ opened: opened?.id === place.id }" @mouseenter="results.highlighted = place.id" @mouseleave="results.highlighted = null">
        <PlaceRow :place="place" :data-entry="place.id" :to="{ name: 'place', params: { id: place.id }, query: route.query }" :highlighted="results.highlighted === place.id">
          <StatusText v-if="opened?.id === place.id" tone="success" class="mark">{{ t('search.lastOpened') }}</StatusText>
        </PlaceRow>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.question {
  position: sticky;
  z-index: 1;
  top: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--coar-spacing-s);
  padding: 12px 16px 8px;
  background: var(--coar-background-neutral-primary);
}

/* On the edge, so that nothing moves when it comes and goes. */
.loading {
  position: absolute;
  inset: auto 16px 0;
}

.summary {
  display: grid;
  gap: 4px;
  padding: 4px 16px 8px;
  outline: none;
}

.rows {
  padding: 0 8px 16px;
}

.opened {
  background: var(--coar-background-accent-tertiary);
}

.mark {
  color: var(--coar-text-accent-primary);
}
</style>
