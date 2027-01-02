<script setup lang="ts">
import { CoarButton, CoarDialogFooter, CoarFormField, CoarNumberInput, CoarSegmentedControl } from '@cocoar/vue-ui';
import { computed, ref } from 'vue';
import type { ChangeSchedule, ScheduleInfo } from '../api/contracts';
import { allDay, here, inZone } from '../domain/fetch-hours';
import { readTime } from '../domain/schedule';
import { useText } from '../i18n';
import ShortField from './ShortField.vue';

/** How often a source is fetched, and at which time of the day. Closes with the change. The hours are those of the reader. */
const props = defineProps<{ schedule: ScheduleInfo; close: (change?: ChangeSchedule) => void }>();

const { t } = useText();
const zone = here();
const now = inZone(props.schedule, zone);
const days = ref<number | null>(now.days);
const when = ref<'anytime' | 'between'>(allDay(now) ? 'anytime' : 'between');
const [from, until] = allDay(now) ? [ref('22:00'), ref('05:00')] : [ref(now.from), ref(now.until)];
const choices = computed(() => (['between', 'anytime'] as const).map((value) => ({ value, label: t(`runs.${value}`) })));

const change = computed<ChangeSchedule | null>(() => {
  // The end of a day is the beginning of the next one.
  const [begin, end] = when.value === 'anytime' ? ['00:00', '00:00'] : [from, until].map(({ value }) => readTime(value)?.replace('24:', '00:'));
  return days.value && begin && end ? { days: days.value, paused: now.paused, from: begin, until: end, zone } : null;
});
</script>

<template>
  <div class="stack">
    <CoarFormField :label="t('runs.days')" :hint="t('runs.daysHint')">
      <CoarNumberInput v-model="days" :min="1" :max="365" :decimals="0" />
    </CoarFormField>
    <div class="group">
      <CoarSegmentedControl v-model="when" :options="choices" size="s" :aria-label="t('runs.when')" />
      <div v-if="when === 'between'" class="row">
        <ShortField v-model="from" :label="t('runs.begin')" :hint="t('form.problem.time')" :read="readTime" />
        <ShortField v-model="until" :label="t('runs.end')" :hint="t('form.problem.time')" :read="readTime" />
      </div>
      <p v-if="when === 'between'" class="muted">{{ t('runs.whenHint', { zone }) }}</p>
    </div>
    <CoarDialogFooter>
      <CoarButton variant="secondary" @click="close()">{{ t('action.cancel') }}</CoarButton>
      <CoarButton :disabled="!change" @click="close(change!)">{{ t('action.save') }}</CoarButton>
    </CoarDialogFooter>
  </div>
</template>
