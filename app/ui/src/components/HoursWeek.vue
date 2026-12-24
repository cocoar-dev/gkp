<script setup lang="ts">
import { CoarIcon, CoarNotice, CoarSpinner } from '@cocoar/vue-ui';
import { computed, watch } from 'vue';
import { api } from '../api/client';
import type { HoursAnswer, HoursDay, HoursInterval, PlaceProfile } from '../api/contracts';
import { addDays, today } from '../domain/days';
import { bars, onLine } from '../domain/tide';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import SourceLine from './SourceLine.vue';

/** The opening hours of a week, drawn like a tide table. */
const props = defineProps<{ place: PlaceProfile }>();
const emit = defineEmits<{ read: [hours: HoursAnswer] }>();

const { t, dayOfWeek } = useText();
const { describe } = useFeedback();
const from = computed(() => today(props.place.timeZone));
// One day more: the line of a day goes on into the next one.
const { data: hours, error, loading, reload } = useLoad(() => api.hours(props.place.id, from.value, addDays(from.value, 7)));
watch(() => [props.place.id, props.place.revision], reload, { immediate: true });
watch(hours, (answer) => answer && emit('read', answer));

const now = computed(() => (hours.value?.opening ? onLine(hours.value.opening.at.slice(11, 16)) : null));
const rows = computed(() =>
  (hours.value?.days ?? []).slice(0, 7).map((day, i) => ({
    ...day,
    today: day.date === from.value,
    bars: bars(hours.value!.days, i),
    text: day.status === 'open' ? day.intervals.map(times).join(', ') : t(`hours.${day.status}`),
    more: [reason(day), ...new Set(day.intervals.map(admission))].filter(Boolean).join(' · '),
  })),
);

function times(interval: HoursInterval): string {
  if (interval.from === '00:00' && interval.until === '24:00') return t('hours.allDay');
  // The spaces do not break: a second interval goes to the next line as a whole.
  return `${interval.from}\u00a0–\u00a0${interval.until}`;
}
function admission({ lastAdmission, lastAdmissionNextDay }: HoursInterval): string {
  return lastAdmission ? t('hours.lastAdmission', { time: lastAdmissionNextDay ? t('hours.nextDay', { time: lastAdmission }) : lastAdmission }) : '';
}
// That nothing is said about a day is what its state tells already.
const reason = (day: HoursDay) => [['weekly', 'not_covered'].includes(day.reason) ? '' : t(`hours.reason.${day.reason}`), day.note].filter(Boolean).join(': ');
</script>

<template>
  <section>
    <div class="head">
      <h2 class="section">{{ t('hours.title') }}</h2>
      <span v-if="hours?.known && hours.source?.key === 'editorial'" class="checked"><i aria-hidden="true" />{{ t('place.checked') }}</span>
    </div>
    <CoarNotice v-if="error" variant="error">{{ describe(error) }}</CoarNotice>
    <CoarSpinner v-else-if="!hours && loading" size="s" :label="t('coar.ui.button.loading')" />
    <p v-else-if="hours && !hours.known" class="nothing"><CoarIcon name="circle-help" size="s" /> {{ t('hours.nothingKnown') }}</p>
    <template v-else-if="hours">
      <CoarNotice v-if="hours.state === 'conflicting'" variant="warning">{{ t('hours.conflicting') }}</CoarNotice>
      <ol class="num">
        <li class="axis" aria-hidden="true">
          <span class="line"><i v-for="hour in [6, 12, 18, 24]" :key="hour" :style="{ left: `${((hour - 6) / 24) * 100}%` }">{{ hour }}</i></span>
        </li>
        <li v-for="day in rows" :key="day.date" :class="{ today: day.today }">
          <span>{{ day.today ? t('hours.today') : dayOfWeek(day.date) }}</span>
          <span class="line" :class="day.status" aria-hidden="true">
            <b v-for="(bar, i) in day.bars" :key="i" :style="{ left: `${bar.left}%`, width: `${bar.width}%` }" />
            <u v-if="day.today && now !== null" :style="{ left: `${now}%` }" />
          </span>
          <span class="time">{{ day.text }}</span>
          <span v-if="day.more" class="more">{{ day.more }}</span>
        </li>
      </ol>
      <p class="muted foot">
        <SourceLine v-if="hours.source" :source="hours.source" /><br v-if="hours.source" />
        <template v-if="hours.timeZone">{{ t('hours.localTime', { zone: hours.timeZone }) }}. </template>
        <template v-if="!hours.holidaysKnown">{{ t('hours.holidays') }}</template>
      </p>
    </template>
  </section>
</template>

<style scoped>
.head {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: 4px 12px;
  margin-bottom: 10px;
}

.checked {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  color: var(--coar-text-accent-primary);
  font-size: 14px;
  font-weight: 550;
}

.checked i {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: currentColor;
}

.nothing {
  display: flex;
  gap: 8px;
  color: var(--coar-text-neutral-secondary);
}

/* All lines are as long as the longest times let them be, so that the hours stand below each other. */
ol {
  display: grid;
  grid-template-columns: auto minmax(60px, 1fr) auto;
  gap: 0 var(--coar-spacing-m);
}

li {
  display: grid;
  grid-column: 1 / -1;
  grid-template-columns: subgrid;
  align-items: center;
  min-height: 36px;
  color: var(--coar-text-neutral-secondary);
  font-size: 15px;
}

.axis {
  min-height: 18px;
}

.axis .line {
  grid-column: 2;
  height: 18px;
  background: none;
}

.axis i {
  position: absolute;
  color: var(--coar-text-neutral-tertiary);
  font-size: 12px;
  font-style: normal;
  transform: translateX(-50%);
}

.axis i:first-child {
  transform: none;
}

.today {
  color: var(--coar-text-neutral-primary);
  font-weight: 600;
}

.line {
  position: relative;
  height: 10px;
  border-radius: var(--coar-button-radius);
  background: var(--chart-water);
}

/* Not known is no water, only its shore. */
.line.unknown {
  height: 0;
  border-radius: 0;
  border-top: 2px dashed var(--coar-border-input);
  background: none;
}

.line b {
  position: absolute;
  top: 0;
  bottom: 0;
  border-radius: var(--coar-button-radius);
  background: var(--chart-ink);
  opacity: 0.55;
}

.today b {
  opacity: 1;
}

.line u {
  position: absolute;
  top: -6px;
  bottom: -6px;
  width: 3px;
  margin-left: -1.5px;
  border-radius: 2px;
  background: var(--chart-flare);
  box-shadow: 0 0 0 2px var(--coar-background-neutral-primary);
}

.line.unknown u {
  top: -12px;
  bottom: -10px;
}

.time {
  text-align: right;
}

.more {
  grid-column: 2 / -1;
  margin: -4px 0 8px;
  color: var(--coar-text-neutral-secondary);
  font-size: 14px;
  font-weight: 400;
}

.foot {
  margin-top: 10px;
}

@media (max-width: 700px) {
  ol {
    column-gap: var(--coar-spacing-s);
  }

  li {
    font-size: 14px;
  }

  /* Two intervals stand below each other, so that the line keeps its length. */
  .time {
    max-width: 6.6em;
    padding: 4px 0;
  }
}
</style>
