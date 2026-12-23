<script setup lang="ts">
import { computed } from 'vue';
import type { OpeningAt, OperatingStatus } from '../api/contracts';
import { openingText } from '../domain/opening';
import { type TextKey, useText } from '../i18n';

/** Whether a place is open. A full dot is open, a hollow one is closed or not known: the same sign as on the chart. */
const props = defineProps<{
  opening?: OpeningAt | null;
  operatingStatus?: OperatingStatus;
  /** The question was about a moment and not about now, so there is no tomorrow. */
  moment?: boolean;
}>();

const { t, dayOfWeek } = useText();
const shut = computed(() => (props.operatingStatus === 'permanently_closed' || props.operatingStatus === 'temporarily_closed' ? props.operatingStatus : null));
const now = computed(() => {
  if (shut.value) return { state: 'closed', text: t(`operating.${shut.value}`) };
  if (!props.opening) return null;
  const { key, time, day, soon } = openingText(props.opening);
  const text: TextKey = `opening.${key === 'opensTomorrow' && props.moment ? 'opensOn' : key}`;
  return { state: soon ? 'soon' : props.opening.status, text: t(text, { time: time ?? '', day: day ? dayOfWeek(day) : '' }) };
});
</script>

<template>
  <span v-if="now" class="state num" :class="now.state"><i aria-hidden="true" />{{ now.text }}</span>
</template>

<style scoped>
.state {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--coar-text-neutral-secondary);
}

i {
  flex: none;
  width: 8px;
  height: 8px;
  border: 1.5px solid currentColor;
  border-radius: 50%;
}

.open,
.soon {
  color: var(--coar-text-semantic-success-bold);
  font-weight: 550;
}

.soon {
  color: var(--coar-text-semantic-warning-bold);
}

.open i,
.soon i {
  background: currentColor;
}

.unknown i {
  border-style: dashed;
}
</style>
