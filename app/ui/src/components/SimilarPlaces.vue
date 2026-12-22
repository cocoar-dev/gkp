<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import type { SimilarPlace } from '../api/contracts';
import { useText } from '../i18n';
import EvidenceLine from './EvidenceLine.vue';
import PlaceRow from './PlaceRow.vue';

/** Warns before the same place is entered twice. */
defineProps<{ places: SimilarPlace[]; busy: boolean }>();
defineEmits<{ create: [] }>();

const { t } = useText();
</script>

<template>
  <section class="similar" role="alert">
    <h2>{{ t('similar.title') }}</h2>
    <p>{{ t('similar.text') }}</p>
    <PlaceRow v-for="({ place, evidence }, i) in places" :key="place.id" :place="{ ...place, metres: null }" :label="String(i + 1)" :to="{ name: 'place', params: { id: place.id } }" target="_blank">
      <EvidenceLine :evidence="evidence" />
    </PlaceRow>
    <div><CoarButton variant="secondary" size="s" :disabled="busy" @click="$emit('create')">{{ t('similar.create') }}</CoarButton></div>
  </section>
</template>

<style scoped>
.similar {
  display: grid;
  gap: 8px;
  padding: 16px;
  border: 1px solid var(--coar-border-semantic-warning-subtle);
  border-radius: var(--coar-panel-radius);
  background: var(--coar-background-semantic-warning-subtlest);
}
</style>
