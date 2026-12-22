<script setup lang="ts">
import { CoarButton, CoarProgressBar, CoarTextInput } from '@cocoar/vue-ui';
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import CategoryFilter from '../components/CategoryFilter.vue';
import PlaceRow from '../components/PlaceRow.vue';
import StateMessage from '../components/StateMessage.vue';
import { type SearchState, emptyReason, fromQuery, toQuery } from '../domain/search';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { places, results } from '../search-session';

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
watch(text, (q) => {
  clearTimeout(typing);
  // A new text asks for a place, wherever it is.
  typing = setTimeout(() => q.trim() !== state.value.q && change({ q, area: null }), 250);
});
watch(() => state.value.q, (q) => {
  if (q !== text.value.trim()) text.value = q;
});
onBeforeUnmount(() => {
  clearTimeout(typing);
  results.highlighted = null;
});

const reason = computed(() => (results.answer && !places.value.length ? emptyReason(results.answer) : null));
</script>

<template>
  <div class="results">
    <form class="question" role="search" @submit.prevent="change({ q: text })">
      <CoarTextInput v-model="text" :placeholder="t('search.placeholder')" clearable />
      <CategoryFilter :selected="state.categories" :include-closed="state.includeClosed" @change="change" />
    </form>

    <div class="summary" aria-live="polite">
      <CoarProgressBar v-if="results.loading" indeterminate size="s" :label="t('coar.ui.button.loading')" />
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
      <CoarButton v-if="state.categories.length" variant="secondary" size="s" @click="change({ categories: [] })">{{ t('search.clear') }}</CoarButton>
      <CoarButton v-if="state.area && state.q" variant="secondary" size="s" @click="change({ area: null })">{{ t('search.everywhere') }}</CoarButton>
    </StateMessage>
    <ul v-else :aria-label="t('search.list')">
      <li v-for="place in places" :key="place.id" @mouseenter="results.highlighted = place.id" @mouseleave="results.highlighted = null">
        <PlaceRow :place="place" :to="{ name: 'place', params: { id: place.id }, query: route.query }" :highlighted="results.highlighted === place.id" />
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
  gap: 8px;
  padding: 12px 16px;
  background: var(--coar-background-neutral-secondary);
}

.summary {
  display: grid;
  gap: 4px;
  min-height: 4px;
  padding: 0 16px 8px;
}

ul {
  display: grid;
  gap: 2px;
  padding: 0 8px 16px;
}
</style>
