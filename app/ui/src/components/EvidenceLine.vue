<script setup lang="ts">
import { CoarTag } from '@cocoar/vue-ui';
import type { Evidence } from '../api/contracts';
import { useText } from '../i18n';

/** Why a record or an input may describe a place, and what speaks against it. */
defineProps<{ evidence: Evidence }>();

const { t, named, percent, distance } = useText();
</script>

<template>
  <span class="evidence">
    <span>{{ t('similar.distance', { distance: distance(evidence.metres) }) }} · {{ t('similar.name', { value: percent(evidence.name) }) }}</span>
    <span class="row">
      <CoarTag v-for="reason in evidence.reasons" :key="reason" size="s" :variant="reason.startsWith('same_') ? 'success' : 'warning'">{{ named('reason', reason) }}</CoarTag>
    </span>
  </span>
</template>

<style scoped>
.evidence {
  display: grid;
  gap: 4px;
  font-size: 13px;
}

.row {
  gap: 4px;
}
</style>
