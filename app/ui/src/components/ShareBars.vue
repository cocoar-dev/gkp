<script setup lang="ts">
import { useText } from '../i18n';

/** How large a part of a whole each item is. */
const props = defineProps<{ items: { name: string; count: number }[]; total: number }>();

const { number, percent } = useText();
const share = (count: number) => (props.total ? count / props.total : 0);
</script>

<template>
  <ul>
    <li v-for="item in items" :key="item.name">
      <span>{{ item.name }}</span>
      <span class="value">{{ percent(share(item.count)) }} <span class="muted">{{ number(item.count) }}</span></span>
      <span class="track" aria-hidden="true"><span class="bar" :style="{ width: `${share(item.count) * 100}%` }" /></span>
    </li>
  </ul>
</template>

<style scoped>
ul {
  display: grid;
  gap: 10px;
}

li {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: 4px 12px;
}

.value {
  font-variant-numeric: tabular-nums;
}

.track {
  grid-column: 1 / -1;
  height: 6px;
  border-radius: 3px;
  background: var(--coar-background-neutral-tertiary);
}

.bar {
  display: block;
  height: 100%;
  border-radius: 3px;
  background: var(--coar-background-accent-primary);
}
</style>
