<script setup lang="ts">
import { computed } from 'vue';
import { addDays, today } from '../domain/days';
import { useText } from '../i18n';

/** How much was asked on each of the last days. The highest bar is the busiest day, whatever its number is: this shows when, not how much. */
const props = defineProps<{ days: { day: string; requests: number }[] }>();

const DAYS = 30;
const HEIGHT = 24;

const { t, number, counted, dayOfWeek } = useText();
const bars = computed(() => {
  const requests = new Map(props.days.map((d) => [d.day, d.requests]));
  const last = today('UTC');
  const most = Math.max(1, ...requests.values());
  return Array.from({ length: DAYS }, (_, i) => {
    const day = addDays(last, i + 1 - DAYS);
    const count = requests.get(day) ?? 0;
    return { day, count, height: count && Math.max(2, (count / most) * HEIGHT) };
  });
});
const used = computed(() => bars.value.filter((bar) => bar.count).length);
</script>

<template>
  <svg :viewBox="`0 0 ${DAYS * 5 - 2} ${HEIGHT + 2}`" :width="DAYS * 5 - 2" :height="HEIGHT + 2" role="img" :aria-label="t('admin.callers.usedOn', { count: number(used), days: DAYS })">
    <g v-for="(bar, i) in bars" :key="bar.day">
      <title>{{ dayOfWeek(bar.day) }}: {{ counted('admin.callers.requests', bar.count) }}</title>
      <!-- The whole column answers the pointer, not only the bar. -->
      <rect class="column" :x="i * 5 - 1" y="0" width="5" :height="HEIGHT + 2" />
      <rect class="base" :x="i * 5" :y="HEIGHT + 1" width="3" height="1" />
      <rect v-if="bar.height" class="bar" :x="i * 5" :y="HEIGHT - bar.height" width="3" :height="bar.height" rx="1" />
    </g>
  </svg>
</template>

<style scoped>
svg {
  display: block;
}

.column {
  fill: transparent;
}

.base {
  fill: var(--coar-border-neutral-secondary);
}

.bar {
  fill: var(--coar-text-neutral-secondary);
}

g:hover > .bar {
  fill: var(--coar-text-neutral-primary);
}
</style>
