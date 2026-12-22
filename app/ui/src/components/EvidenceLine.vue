<script setup lang="ts">
import type { Evidence } from '../api/contracts';
import { useText } from '../i18n';
import StatusText from './StatusText.vue';

/** Why a record or an input may describe a place, and what speaks against it. */
defineProps<{ evidence: Evidence }>();

const { t, named, percent, distance } = useText();
</script>

<template>
  <span class="evidence">
    <span>{{ t('similar.distance', { distance: distance(evidence.metres) }) }} · {{ t('similar.name', { value: percent(evidence.name) }) }}</span>
    <span class="row">
      <StatusText v-for="reason in evidence.reasons" :key="reason" :tone="reason.startsWith('same_') ? 'success' : 'warning'">{{ named('reason', reason) }}</StatusText>
    </span>
  </span>
</template>

<style scoped>
.evidence {
  display: grid;
  gap: 2px;
  font-size: var(--coar-ui-font-size);
}

.row {
  gap: 0 12px;
}
</style>
