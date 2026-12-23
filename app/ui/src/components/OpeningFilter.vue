<script setup lang="ts">
import { CoarButton, CoarFormField, CoarPlainDateTimePicker, CoarPopover } from '@cocoar/vue-ui';
import { Temporal } from '@js-temporal/polyfill';
import { ref, watch } from 'vue';
import type { SearchState } from '../domain/search';
import { useText } from '../i18n';

/** Asks for what is open, now or at another moment. */
const props = defineProps<{ open: SearchState['open']; at: string | null }>();
const emit = defineEmits<{ change: [part: Pick<SearchState, 'open' | 'at'>] }>();

const { t, dayOfWeek } = useText();
const moment = ref<Temporal.PlainDateTime | null>(null);
watch(() => props.at, (at) => (moment.value = at ? Temporal.PlainDateTime.from(at) : null), { immediate: true });
/** A choice does not close the popover around it. A new one starts closed. */
const used = ref(0);

function show(): void {
  if (!moment.value) return;
  used.value++;
  emit('change', { open: props.open || 'yes', at: moment.value.toString({ smallestUnit: 'minute' }) });
}
</script>

<template>
  <CoarButton size="s" icon-start="clock" :variant="open ? 'primary' : 'secondary'" :aria-pressed="!!open" @click="emit('change', { open: open ? '' : 'yes', at: null })">
    {{ open && at ? t('search.open.at', { moment: `${dayOfWeek(at.slice(0, 10))}, ${at.slice(11)}` }) : t('search.open.now') }}
  </CoarButton>
  <CoarPopover :key="used" mode="click">
    <CoarButton size="s" variant="secondary" icon-start="calendar" :aria-label="t('search.open.when')" />
    <template #content>
      <form class="when" @submit.prevent="show">
        <h2>{{ t('search.open.question') }}</h2>
        <CoarFormField :label="t('search.open.moment')"><CoarPlainDateTimePicker v-model="moment" /></CoarFormField>
        <CoarButton type="submit" size="s" :disabled="!moment">{{ t('search.open.show') }}</CoarButton>
      </form>
    </template>
  </CoarPopover>
</template>

<style scoped>
.when {
  display: grid;
  justify-items: start;
  gap: var(--coar-spacing-m);
  width: min(320px, calc(100vw - 32px));
  padding: var(--coar-spacing-m);
}

.when > :nth-child(2) {
  width: 100%;
}
</style>
