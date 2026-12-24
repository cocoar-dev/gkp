<script setup lang="ts">
import { CoarButton, CoarIcon, CoarProgressBar, CoarTextInput } from '@cocoar/vue-ui';
import { computed, nextTick, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';
import { type SearchState, emptyReason, fromQuery, toQuery } from '../domain/search';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { places, results, resultsBack } from '../search-session';
import CategoryFilter from './CategoryFilter.vue';
import HitRow from './HitRow.vue';
import OpeningFilter from './OpeningFilter.vue';
import StateMessage from './StateMessage.vue';
import StatusText from './StatusText.vue';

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
  if (text.value.trim() !== state.value.q) change({ q: text.value, area: null, near: null });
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

const reason = computed(() => {
  if (!results.answer || places.value.length) return null;
  const why = emptyReason(results.answer);
  // The catalog may have places whose hours it does not know.
  return state.value.open === 'yes' && why !== 'not_covered' ? 'none_open' : why;
});
const filtered = computed(() => state.value.categories.length + state.value.features.length > 0);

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
      <label class="visually-hidden" for="question">{{ t('home.ask') }}</label>
      <CoarTextInput id="question" v-model="text" size="l" :placeholder="t('search.placeholder')" clearable>
        <template #prefix><CoarIcon name="search" size="m" /></template>
      </CoarTextInput>
      <div class="filters">
        <OpeningFilter :open="state.open" :at="state.at" @change="change" />
        <CategoryFilter :selected="state.categories" :features="state.features" :include-closed="state.includeClosed" @change="change" />
        <CoarButton v-if="state.near" size="s" variant="tertiary" icon-start="locate-fixed" icon-end="x" :aria-label="t('search.without', { name: t('search.near') })" @click="change({ near: null })">{{ t('search.near') }}</CoarButton>
      </div>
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
        <p v-if="state.open === 'yes'" class="muted">{{ t('search.unknownHidden') }} <CoarButton variant="ghost" size="xs" @click="change({ open: 'maybe' })">{{ t('search.unknownShow') }}</CoarButton></p>
        <p v-if="results.answer.truncated" class="muted">{{ t('search.truncated', { count: places.length }) }}</p>
        <p v-if="results.answer.coverage === 'partly' || results.answer.coverage === 'none'" class="muted">{{ t(`search.${results.answer.coverage}`) }}</p>
      </template>
    </div>

    <StateMessage v-if="results.error" icon="triangle-alert" :title="t('error.title')" :text="describe(results.error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="$emit('changed')">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <StateMessage v-else-if="reason" :icon="reason === 'no_match' ? 'search' : 'circle-help'" :title="t(`empty.${reason}.title`)" :text="t(`empty.${reason}.text`)">
      <CoarButton v-if="reason === 'none_open'" size="s" @click="change({ open: 'maybe' })">{{ t('search.unknownShow') }}</CoarButton>
      <CoarButton v-if="filtered" variant="secondary" size="s" @click="change({ categories: [], features: [] })">{{ t('search.clear') }}</CoarButton>
      <CoarButton v-if="state.area && state.q" variant="secondary" size="s" @click="change({ area: null })">{{ t('search.everywhere') }}</CoarButton>
    </StateMessage>
    <ul v-else class="hits" :aria-label="t('search.list')">
      <li v-for="place in places" :key="place.id" :class="{ opened: opened?.id === place.id }" @mouseenter="results.highlighted = place.id" @mouseleave="results.highlighted = null">
        <HitRow :place="place" :data-entry="place.id" :to="{ name: 'place', params: { id: place.id }, query: route.query }" :highlighted="results.highlighted === place.id" :moment="!!state.at" :walk="!!state.near">
          <StatusText v-if="opened?.id === place.id" tone="success" class="mark">{{ t('search.lastOpened') }}</StatusText>
        </HitRow>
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
  gap: 12px;
  padding: 16px 16px 12px;
  background: var(--coar-background-neutral-primary);
}

.filters {
  display: flex;
  flex-wrap: wrap;
  gap: var(--coar-spacing-s);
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

.hits {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 2px;
  /* The last one stays above the button that turns to the map. */
  padding: 0 8px 80px;
}

.opened {
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-accent-tertiary);
}

.mark {
  color: var(--coar-text-accent-primary);
}
</style>
