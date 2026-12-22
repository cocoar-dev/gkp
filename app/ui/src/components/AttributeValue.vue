<script setup lang="ts">
import { computed } from 'vue';
import type { Address, JsonValue, LocalizedText, OperatingStatus, Position, Schedule } from '../api/contracts';
import { addressLine, positionText, webLink } from '../domain/attributes';
import { type WeekPlan, toPlan, weekLines } from '../domain/schedule';
import { useText } from '../i18n';
import { useCategoryName } from './category-name';

/** The value of any attribute as a person reads it. */
const props = defineProps<{ attribute: string; value: JsonValue | undefined }>();

const { t, language, counted, weekday, monthDay } = useText();
const categoryName = useCategoryName();

const link = computed(() => (props.attribute === 'website' ? webLink(props.value) : null));
const schedule = computed(() => (props.attribute === 'opening_hours' ? toPlan(props.value as unknown as Schedule) : null));

const text = computed(() => {
  const { attribute, value } = props;
  if (value === null || value === undefined) return t('history.nothing');
  switch (attribute) {
    case 'category':
      return categoryName(String(value));
    case 'position':
      return positionText(value as unknown as Position);
    case 'address':
      return addressLine(value as Address);
    case 'operating_status':
      return t(`operating.${value as OperatingStatus}`);
    case 'visit_minutes':
      return t('place.minutes', { count: Number(value) });
    case 'short_description': {
      const { de, en } = value as LocalizedText;
      return (language.value === 'de' ? [de, en] : [en, de]).filter(Boolean).join('\n');
    }
    case 'source_datasets':
      return (value as unknown as { dataset: string; license?: string }[]).map((d) => (d.license ? `${d.dataset} (${d.license})` : d.dataset)).join(', ');
    default:
      if (Array.isArray(value)) return value.map((v) => (typeof v === 'object' ? JSON.stringify(v) : v)).join(', ');
      return typeof value === 'object' ? JSON.stringify(value) : String(value);
  }
});

function lines(week: WeekPlan) {
  return weekLines(week).map((line) => ({
    days: line.first === line.last ? weekday(line.first) : `${weekday(line.first)} – ${weekday(line.last)}`,
    hours:
      line.status === 'open'
        ? line.intervals.map((i) => `${i.from} – ${i.until}${i.lastAdmission ? ` (${t('hours.lastAdmission', { time: i.lastAdmission })})` : ''}`).join(', ')
        : t(`hours.${line.status}`),
  }));
}
</script>

<template>
  <a v-if="link" :href="link" target="_blank" rel="noopener noreferrer">{{ value }}</a>
  <a v-else-if="value && attribute === 'phone'" :href="`tel:${String(value).replace(/[^+\d]/g, '')}`">{{ value }}</a>
  <a v-else-if="value && attribute === 'email'" :href="`mailto:${encodeURIComponent(String(value)).replace('%40', '@')}`">{{ value }}</a>
  <span v-else-if="schedule && value" class="schedule">
    <template v-for="(week, i) in schedule.weeks" :key="i">
      <strong v-if="week.season">{{ t('schedule.season') }} {{ monthDay(week.season.from) }} – {{ monthDay(week.season.until) }}</strong>
      <span v-for="line in lines(week)" :key="line.days" class="line">
        <span class="days">{{ line.days }}</span><span>{{ line.hours }}</span>
      </span>
    </template>
    <span v-if="schedule.exceptions.length" class="muted">{{ counted('hours.exceptions', schedule.exceptions.length) }}</span>
  </span>
  <span v-else class="text">{{ text }}</span>
</template>

<style scoped>
a,
.text {
  overflow-wrap: anywhere;
  white-space: pre-line;
}

.schedule {
  display: grid;
  gap: 2px;
  font-variant-numeric: tabular-nums;
}

.line {
  display: grid;
  grid-template-columns: 5.5em minmax(0, 1fr);
}

.days {
  color: var(--coar-text-neutral-secondary);
}
</style>
