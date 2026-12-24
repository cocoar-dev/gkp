<script setup lang="ts">
import { CoarIcon } from '@cocoar/vue-ui';
import { categorySign } from '../icons';

/** `label` replaces the sign, to connect a row with its marker on the map. */
defineProps<{ category: string; label?: string }>();
</script>

<template>
  <span class="symbol" :class="{ label }" aria-hidden="true">
    <template v-if="label">{{ label }}</template>
    <CoarIcon v-else :name="categorySign(category)" size="m" />
  </span>
</template>

<style scoped>
.symbol {
  display: grid;
  place-items: center;
  align-self: center;
  width: 36px;
  height: 36px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-tertiary);
  color: var(--chart-ink);
}

/* As the letter on the chart. */
.label {
  border-radius: 50%;
  background: var(--chart-ink);
  color: var(--chart-paper);
  font-weight: 650;
}
</style>
