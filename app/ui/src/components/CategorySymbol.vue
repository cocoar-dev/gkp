<script setup lang="ts">
import { computed } from 'vue';
import { categoryOf } from '../session';

/** `label` replaces the symbol, to connect a row with its marker on the map. */
const props = defineProps<{ category: string; label?: string }>();
const known = computed(() => categoryOf(props.category));
</script>

<template>
  <span class="symbol" :style="{ '--group': known.group?.color }" aria-hidden="true">{{ label ?? known.category?.emoji ?? '📍' }}</span>
</template>

<style scoped>
.symbol {
  display: grid;
  place-items: center;
  width: 36px;
  height: 36px;
  border-radius: 10px;
  background: color-mix(in srgb, var(--group, var(--coar-text-neutral-secondary)) 16%, var(--coar-background-neutral-primary));
  font-size: 18px;
  font-weight: 600;
  line-height: 1;
}
</style>
