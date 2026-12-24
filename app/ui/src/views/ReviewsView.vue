<script setup lang="ts">
import { CoarButton, CoarIcon, CoarSegmentedControl, CoarSpinner, useDialog } from '@cocoar/vue-ui';
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue';
import { useRouter } from 'vue-router';
import { ApiError, api } from '../api/client';
import type { DecideReview, Position, ReviewInfo } from '../api/contracts';
import CareTabs from '../components/CareTabs.vue';
import CategorySymbol from '../components/CategorySymbol.vue';
import NoteDialog from '../components/NoteDialog.vue';
import PlaceMap, { type MapPlace } from '../components/PlaceMap.vue';
import ReviewCase from '../components/ReviewCase.vue';
import SplitLayout from '../components/SplitLayout.vue';
import StateMessage from '../components/StateMessage.vue';
import { type TextKey, useText } from '../i18n';
import { useFeedback } from '../feedback';
import { useLoad } from '../load';
import { forgetResults } from '../search-session';
import { wayBack } from '../way-back';

const props = defineProps<{ id?: string }>();

const router = useRouter();
const dialog = useDialog();
const { t, counted } = useText();
const { describe, done, fail } = useFeedback();
const map = useTemplateRef('map');
const kind = ref<'' | ReviewInfo['kind']>('');
const { data, error, loading, reload } = useLoad(() => api.reviews(kind.value || undefined));
const busy = ref(false);
const highlighted = ref<string | null>(null);

watch(kind, reload, { immediate: true });

const kinds = computed(() => [
  { value: '' as const, label: t('reviews.all') },
  { value: 'match' as const, label: t('reviews.kind.match') },
  { value: 'continuity' as const, label: t('reviews.kind.continuity') },
]);
const current = computed(() => data.value?.items.find((r) => String(r.id) === props.id) ?? null);

// The way to a case and back

const list = useTemplateRef('list');
const title = useTemplateRef('title');
const casesBack = wayBack();
watch(() => props.id, (id, before) => {
  // Still the list: the page changes after this.
  if (id && !before) casesBack.leave(list.value!, { list: '', id, name: '' });
});
watch(() => props.id, async (id) => {
  if (id || !casesBack.left.value) return;
  await nextTick();
  if (!list.value) return;
  casesBack.scrollBack(list.value);
  // The case may be decided by now.
  if (!casesBack.focusEntry(list.value)) title.value?.focus();
}, { flush: 'post' });

const claims = (review: ReviewInfo) => review.proposed ?? review.record.claims;

/** The record and everything it could be. */
const markers = computed<MapPlace[]>(() => {
  const review = current.value;
  if (!review) return [];
  const { name, category, position } = claims(review);
  return [
    { id: 'record', name: String(name), category: String(category), position: position as unknown as Position, label: '?' },
    // The place of a new record is where the record is.
    ...(review.kind === 'continuity' ? [{ ...review.place }] : []),
    ...review.candidates.map((c, i) => ({ ...c.place, label: String(i + 1) })),
  ];
});
watch(markers, async (list) => {
  await nextTick();
  if (list.length) map.value?.fit(list.map((p) => p.position));
}, { immediate: true, flush: 'post' });

async function decide(decision: DecideReview['decision'], placeId?: string): Promise<void> {
  const review = current.value;
  if (!review || busy.value) return;
  const label: TextKey = `reviews.${decision}`;
  let note: string | undefined;
  if (decision === 'dismiss') {
    note = await dialog.open<string>(NoteDialog, { title: t(label), size: 's' }, { text: String(claims(review).name), action: t('action.confirm') }).result;
    if (note === undefined) return;
  }
  busy.value = true;
  try {
    await api.decide(review.id, { decision, placeId, note: note || null });
    done(t('reviews.done'));
    forgetResults();
    await next(review.id);
  } catch (reason) {
    if (reason instanceof ApiError && reason.code === 'not_found') {
      done(t('reviews.gone'));
      await next(review.id);
    } else fail(reason);
  } finally {
    busy.value = false;
  }
}

/** Goes on with the case after the decided one. */
async function next(decided: number): Promise<void> {
  const items = data.value?.items ?? [];
  const index = items.findIndex((r) => r.id === decided);
  const following = items[index + 1] ?? items[index - 1];
  await reload();
  await router.replace({ name: 'reviews', params: { id: following?.id ?? '' } });
}
</script>

<template>
  <SplitLayout wide>
    <div ref="list" class="reviews">
      <template v-if="current">
        <div class="bar"><CoarButton variant="ghost" size="s" icon-start="arrow-left" :to="{ name: 'reviews' }">{{ t('reviews.list') }}</CoarButton></div>
        <ReviewCase :review="current" :busy="busy" :highlighted="highlighted" @decide="decide" @hover="highlighted = $event" />
      </template>
      <template v-else>
        <div><CareTabs at="reviews" /></div>
        <div>
          <h1 ref="title" tabindex="-1">{{ t('reviews.title') }}</h1>
          <p v-if="data?.open" class="muted">{{ counted('reviews.count', data.open) }}</p>
        </div>
        <div><CoarSegmentedControl v-model="kind" :options="kinds" :aria-label="t('reviews.title')" /></div>
        <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
          <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
        </StateMessage>
        <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
        <StateMessage v-else-if="data && !data.items.length" icon="check-circle-2" :title="t('reviews.empty')" :text="data.open ? undefined : t('reviews.emptyText')" />
        <ul v-else class="rows" :aria-label="t('reviews.list')">
          <li v-for="review in data?.items" :key="review.id">
            <RouterLink :to="{ name: 'reviews', params: { id: review.id } }" class="case" :data-entry="review.id">
              <CategorySymbol :category="String(claims(review).category)" />
              <span>
                <span class="place-name">{{ claims(review).name }}</span><br />
                <span class="kind">{{ t(`reviews.kind.${review.kind}`) }} · {{ review.record.sourceName }}</span>
              </span>
              <CoarIcon name="chevron-right" size="s" />
            </RouterLink>
          </li>
        </ul>
      </template>
    </div>
    <template #map>
      <PlaceMap ref="map" :places="markers" selected="record" :highlighted="highlighted" @hover="highlighted = $event" />
    </template>
  </SplitLayout>
</template>

<style scoped>
.reviews {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 20px;
  align-content: start;
  padding: 16px;
}

/* The way back stays in reach. */
.bar {
  position: sticky;
  z-index: 1;
  top: 0;
  margin: -16px -16px -12px;
  padding: 8px;
  background: var(--coar-background-neutral-primary);
}

.case {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 12px;
  padding: 6px 12px;
  border-radius: var(--coar-card-radius);
  color: inherit;
  text-decoration: none;
}

.case:hover {
  background: var(--coar-background-neutral-tertiary);
}

.case:focus-visible {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
  outline-offset: calc(var(--coar-focus-width) * -1);
}

.kind {
  color: var(--coar-text-neutral-secondary);
  font-size: var(--coar-ui-font-size);
}
</style>
