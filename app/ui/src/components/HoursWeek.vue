<script setup lang="ts">
import { CoarIcon, CoarNotice, CoarSpinner } from '@cocoar/vue-ui';
import { computed, watch } from 'vue';
import { api } from '../api/client';
import type { HoursDay, HoursInterval, PlaceProfile } from '../api/contracts';
import { addDays, today } from '../domain/days';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';

const props = defineProps<{ place: PlaceProfile }>();

const { t, dayOfWeek } = useText();
const { describe } = useFeedback();
const from = computed(() => today(props.place.timeZone));
const { data: hours, error, loading, reload } = useLoad(() => api.hours(props.place.id, from.value, addDays(from.value, 6)));
watch(() => [props.place.id, props.place.revision], reload, { immediate: true });

const icons = { open: 'check', closed: 'minus', unknown: 'circle-help' } as const;

function times(interval: HoursInterval): string {
  if (interval.from === '00:00' && interval.until === '24:00') return t('hours.allDay');
  return `${interval.from} – ${interval.untilNextDay ? t('hours.nextDay', { time: interval.until }) : interval.until}`;
}
function admission({ lastAdmission, lastAdmissionNextDay }: HoursInterval): string {
  return lastAdmission ? t('hours.lastAdmission', { time: lastAdmissionNextDay ? t('hours.nextDay', { time: lastAdmission }) : lastAdmission }) : '';
}
const reason = (day: HoursDay) => [day.reason === 'weekly' ? '' : t(`hours.reason.${day.reason}`), day.note].filter(Boolean).join(': ');
</script>

<template>
  <section class="panel stack">
    <div class="row head">
      <h2>{{ t('hours.title') }}</h2>
      <span v-if="hours?.known && hours.timeZone" class="muted">{{ t('hours.localTime', { zone: hours.timeZone }) }}</span>
    </div>
    <CoarNotice v-if="error" variant="error">{{ describe(error) }}</CoarNotice>
    <CoarSpinner v-else-if="!hours && loading" size="s" :label="t('coar.ui.button.loading')" />
    <p v-else-if="hours && !hours.known" class="nothing"><CoarIcon name="circle-help" size="s" /> {{ t('hours.nothingKnown') }}</p>
    <template v-else-if="hours">
      <CoarNotice v-if="hours.state === 'conflicting'" variant="warning">{{ t('hours.conflicting') }}</CoarNotice>
      <ol>
        <li v-for="day in hours.days" :key="day.date" :class="day.status">
          <span class="date">{{ day.date === from ? t('hours.today') : dayOfWeek(day.date) }}</span>
          <CoarIcon :name="icons[day.status]" size="s" />
          <span class="what">
            <span v-if="day.status !== 'open'">{{ t(`hours.${day.status}`) }}</span>
            <span v-for="interval in day.intervals" :key="interval.from">
              {{ times(interval) }} <span class="muted">{{ admission(interval) }}</span>
            </span>
            <span v-if="reason(day)" class="muted">{{ reason(day) }}</span>
          </span>
        </li>
      </ol>
      <p v-if="!hours.holidaysKnown" class="muted">{{ t('hours.holidays') }}</p>
    </template>
  </section>
</template>

<style scoped>
.stack {
  gap: 12px;
}

.head {
  justify-content: space-between;
}

.nothing {
  display: flex;
  gap: 8px;
  color: var(--coar-text-neutral-secondary);
}

ol {
  display: grid;
  gap: 2px;
}

li {
  display: grid;
  grid-template-columns: 6.5em auto minmax(0, 1fr);
  gap: 8px;
  padding: 4px 8px;
  border-left: 3px solid var(--coar-border-neutral-tertiary);
  font-variant-numeric: tabular-nums;
}

/* Shape, icon and text differ, not only the colour. */
.open {
  border-left-color: var(--coar-background-semantic-success-bold);
}

.open > :nth-child(2) {
  color: var(--coar-text-semantic-success-bold);
}

.closed {
  color: var(--coar-text-neutral-secondary);
}

.unknown {
  border-left-style: dashed;
  border-left-color: var(--coar-border-input);
  color: var(--coar-text-neutral-secondary);
  font-style: italic;
}

.what {
  display: grid;
}
</style>
