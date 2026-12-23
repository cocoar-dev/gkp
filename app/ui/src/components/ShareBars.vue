<script setup lang="ts">
import { CoarProgressBar } from '@cocoar/vue-ui';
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
      <span class="num">{{ percent(share(item.count)) }} <span class="muted">{{ number(item.count) }}</span></span>
      <!-- A picture of the number next to it, not a progress to announce. -->
      <CoarProgressBar class="bar" size="s" :value="item.count" :max="total || 1" aria-hidden="true" />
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

/* Numbers to read. The accent stays with what people mark. */
.bar {
  --coar-background-accent-primary: var(--coar-text-neutral-secondary);

  grid-column: 1 / -1;
}
</style>
