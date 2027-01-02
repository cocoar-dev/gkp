<script setup lang="ts">
import { computed } from 'vue';
import type { BatchResult } from '../api/contracts';
import { useText } from '../i18n';

/** What a published delivery did to the catalog. */
const props = defineProps<{ result: BatchResult }>();

const { t, number } = useText();
const names = ['created', 'matched', 'merged', 'changed', 'unchanged', 'open', 'missing', 'unlinked', 'placesChanged'] as const;
/** Only a source that adds to places of others can have records without a place. */
const shown = computed(() => names.filter((name) => name !== 'unlinked' || props.result.unlinked > 0));
</script>

<template>
  <dl>
    <div v-for="name in shown" :key="name">
      <dt class="muted">{{ t(`imports.result.${name}`) }}</dt>
      <dd class="num">{{ number(result[name]) }}</dd>
    </div>
  </dl>
</template>

<style scoped>
dl {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 24px;
}

dd {
  font-weight: 600;
}
</style>
