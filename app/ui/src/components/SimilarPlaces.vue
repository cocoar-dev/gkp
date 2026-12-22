<script setup lang="ts">
import { CoarButton, CoarCard } from '@cocoar/vue-ui';
import type { SimilarPlace } from '../api/contracts';
import { useText } from '../i18n';
import EvidenceLine from './EvidenceLine.vue';
import PlaceRow from './PlaceRow.vue';
import StatusText from './StatusText.vue';

/** Warns before the same place is entered twice. */
defineProps<{ places: SimilarPlace[]; busy: boolean }>();
defineEmits<{ create: [] }>();

const { t } = useText();
</script>

<template>
  <CoarCard borderless role="alert">
    <h2><StatusText tone="warning">{{ t('similar.title') }}</StatusText></h2>
    <p>{{ t('similar.text') }}</p>
    <div class="rows">
      <PlaceRow v-for="({ place, evidence }, i) in places" :key="place.id" :place="{ ...place, metres: null }" :label="String(i + 1)" :to="{ name: 'place', params: { id: place.id } }" target="_blank">
        <EvidenceLine :evidence="evidence" />
      </PlaceRow>
    </div>
    <CoarButton variant="tertiary" size="s" :disabled="busy" @click="$emit('create')">{{ t('similar.create') }}</CoarButton>
  </CoarCard>
</template>

<style scoped>
.rows {
  --row-surface: var(--coar-background-neutral-primary);

  margin: 12px 0;
}
</style>
