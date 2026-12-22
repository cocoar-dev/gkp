<script setup lang="ts">
import { CoarButton, CoarTable } from '@cocoar/vue-ui';
import { computed, onMounted, useTemplateRef, watch } from 'vue';
import type { DecideReview, ReviewInfo } from '../api/contracts';
import { canonical, inOrder } from '../domain/attributes';
import { useText } from '../i18n';
import { arrive } from '../way-back';
import AttributeValue from './AttributeValue.vue';
import EvidenceLine from './EvidenceLine.vue';
import PlaceRow from './PlaceRow.vue';
import StatusText from './StatusText.vue';

const props = defineProps<{ review: ReviewInfo; busy: boolean; highlighted: string | null }>();
defineEmits<{ decide: [decision: DecideReview['decision'], placeId?: string]; hover: [id: string | null] }>();

const { t, named } = useText();
const heading = useTemplateRef('heading');
onMounted(() => arrive(heading.value));
watch(() => props.review.id, () => arrive(heading.value), { flush: 'post' });

const isContinuity = computed(() => props.review.kind === 'continuity');
const rows = computed(() => {
  const { record, proposed } = props.review;
  const now = proposed ?? record.claims;
  const names = new Set([...Object.keys(record.claims), ...Object.keys(now)]);
  return inOrder([...names]).map((attribute) => ({
    attribute,
    before: record.claims[attribute],
    now: now[attribute],
    differs: canonical(record.claims[attribute]) !== canonical(now[attribute]),
  }));
});
</script>

<template>
  <div>
    <h1 ref="heading" tabindex="-1">{{ t(isContinuity ? 'reviews.continuityQuestion' : 'reviews.matchQuestion') }}</h1>
    <p v-if="!isContinuity" class="muted">{{ t('reviews.matchText') }}</p>
  </div>

  <section class="group">
    <h2>{{ t('reviews.record', { source: review.record.sourceName }) }}</h2>
    <p class="muted">{{ review.record.externalId }} · {{ t('place.release', { release: review.record.release }) }}</p>
    <CoarTable separated compact :hover="false" class="record">
      <thead v-if="isContinuity">
        <tr>
          <td></td>
          <th scope="col">{{ t('reviews.before') }}</th>
          <th scope="col">{{ t('reviews.now') }}</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="row in rows" :key="row.attribute">
          <th scope="row">{{ named('attribute', row.attribute) }}</th>
          <td v-if="isContinuity"><AttributeValue :attribute="row.attribute" :value="row.before" /></td>
          <td>
            <AttributeValue :attribute="row.attribute" :value="row.now" />
            <StatusText v-if="isContinuity && row.differs" tone="warning" class="differs">{{ t('reviews.changed') }}</StatusText>
          </td>
        </tr>
      </tbody>
    </CoarTable>
  </section>

  <section v-if="isContinuity" class="group">
    <h2>{{ t('reviews.place') }}</h2>
    <div class="rows">
      <div class="candidate" @mouseenter="$emit('hover', review.place.id)" @mouseleave="$emit('hover', null)">
        <PlaceRow :place="{ ...review.place, metres: null }" :to="{ name: 'place', params: { id: review.place.id } }" target="_blank" :highlighted="highlighted === review.place.id" />
        <CoarButton size="s" icon-start="check" :disabled="busy" @click="$emit('decide', 'keep')">{{ t('reviews.keep') }}</CoarButton>
      </div>
    </div>
  </section>

  <section v-if="!isContinuity || review.candidates.length" class="group">
    <h2>{{ t('reviews.candidates') }}</h2>
    <p v-if="!review.candidates.length" class="muted">{{ t('reviews.noCandidates') }}</p>
    <div v-else class="rows">
      <div v-for="({ place, evidence }, i) in review.candidates" :key="place.id" class="candidate" @mouseenter="$emit('hover', place.id)" @mouseleave="$emit('hover', null)">
        <PlaceRow :place="{ ...place, metres: null }" :label="String(i + 1)" :to="{ name: 'place', params: { id: place.id } }" target="_blank" :highlighted="highlighted === place.id">
          <EvidenceLine :evidence="evidence" />
        </PlaceRow>
        <CoarButton size="s" icon-start="link" :disabled="busy" @click="$emit('decide', 'link', place.id)">{{ t(isContinuity ? 'reviews.linkRecord' : 'reviews.link') }}</CoarButton>
      </div>
    </div>
  </section>

  <div class="row">
    <CoarButton variant="secondary" icon-start="plus" :disabled="busy" @click="$emit('decide', 'create')">{{ t('reviews.create') }}</CoarButton>
    <CoarButton variant="ghost" icon-start="x-circle" :disabled="busy" @click="$emit('decide', 'dismiss')">{{ t('reviews.dismiss') }}</CoarButton>
  </div>
</template>

<style scoped>
.record {
  table-layout: fixed;
}

.record :is(td, th) {
  vertical-align: top;
}

.record tbody th {
  color: var(--coar-text-neutral-secondary);
  font-weight: 400;
}

.record :is(tbody th, thead td) {
  width: 8em;
}

.differs {
  display: block;
}

.candidate {
  display: grid;
  gap: 4px;
  justify-items: start;
  padding-bottom: 12px;
}

.candidate > :first-child {
  width: 100%;
}

/* In line with the text of the place. */
.candidate > :last-child {
  margin-left: 60px;
}
</style>
