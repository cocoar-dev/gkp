<script setup lang="ts">
import { CoarButton, CoarFormField, CoarSegmentedControl, CoarSelect, CoarTextInput } from '@cocoar/vue-ui';
import { computed } from 'vue';
import type { Weekday } from '../api/contracts';
import { type DayPlan, type SchedulePlan, WEEKDAYS, type WeekPlan, emptyWeek, readMonthDay } from '../domain/schedule';
import { useText } from '../i18n';
import DateField from './DateField.vue';
import IntervalList from './IntervalList.vue';
import ShortField from './ShortField.vue';

const plan = defineModel<SchedulePlan>({ required: true });
const { t, weekday } = useText();

const statuses = computed(() => (['unknown', 'closed', 'open'] as const).map((value) => ({ value, label: t(`hours.${value}`) })));
const holidays = computed(() => [
  { value: 'regular' as const, label: t('schedule.holidaysRegular') },
  { value: 'closed' as const, label: t('schedule.holidaysClosed') },
]);
// Day before month, in the order both languages of the UI use.
const showDay = (day: string) => `${Number(day.slice(3))}.${Number(day.slice(0, 2))}.`;

function setStatus(day: DayPlan, status: DayPlan['status']): void {
  day.status = status;
  if (status === 'open' && !day.intervals.length) day.intervals.push({ from: '', until: '' });
}

function copyToAll(week: WeekPlan, from: Weekday): void {
  for (const day of WEEKDAYS) if (day !== from) week.days[day] = JSON.parse(JSON.stringify(week.days[from]));
}
</script>

<template>
  <div class="stack">
    <section v-for="(week, i) in plan.weeks" :key="i" class="group">
      <div v-if="week.season" class="season">
        <ShortField v-model="week.season.from" :label="t('schedule.seasonFrom')" :hint="t('form.problem.day')" :read="readMonthDay" :show="showDay" />
        <ShortField v-model="week.season.until" :label="t('schedule.seasonUntil')" :hint="t('form.problem.day')" :read="readMonthDay" :show="showDay" />
        <CoarButton variant="ghost" size="s" icon-start="trash-2" @click="plan.weeks.splice(i, 1)">{{ t('action.remove') }}</CoarButton>
      </div>
      <h3 v-else-if="plan.weeks.length > 1">{{ t('schedule.regularWithSeasons') }}</h3>
      <div class="rows">
        <div v-for="day in WEEKDAYS" :key="day" class="day">
          <strong>{{ weekday(day) }}</strong>
          <CoarSegmentedControl
            :model-value="week.days[day].status"
            :options="statuses"
            size="s"
            :aria-label="t('schedule.status', { day: weekday(day) })"
            @update:model-value="setStatus(week.days[day], $event)"
          />
          <IntervalList v-if="week.days[day].status === 'open'" v-model="week.days[day].intervals" class="hours">
            <CoarButton variant="ghost" size="xs" icon-start="copy" @click="copyToAll(week, day)">{{ t('schedule.copy') }}</CoarButton>
          </IntervalList>
        </div>
      </div>
    </section>
    <p class="muted">{{ t('schedule.hint') }}</p>
    <div>
      <CoarButton variant="secondary" size="s" icon-start="plus" @click="plan.weeks.push(emptyWeek({ from: '', until: '' }))">{{ t('schedule.addSeason') }}</CoarButton>
    </div>

    <h3>{{ t('schedule.exceptions') }}</h3>
    <div v-if="plan.exceptions.length" class="rows">
      <section v-for="(exception, i) in plan.exceptions" :key="i" class="record exception">
        <div class="fields">
          <DateField :model-value="exception.from || null" :label="t('schedule.exceptionFrom')" @update:model-value="exception.from = $event ?? ''" />
          <DateField :model-value="exception.until || null" :label="t('schedule.exceptionUntil')" @update:model-value="exception.until = $event ?? ''" />
          <CoarFormField :label="t('schedule.exceptionNote')">
            <CoarTextInput :model-value="exception.note ?? ''" @update:model-value="exception.note = $event" />
          </CoarFormField>
        </div>
        <div class="row">
          <CoarSegmentedControl
            :model-value="exception.intervals.length ? 'open' : 'closed'"
            :options="statuses.slice(1)"
            size="s"
            :aria-label="t('attribute.opening_hours')"
            @update:model-value="exception.intervals = $event === 'open' ? [{ from: '', until: '' }] : []"
          />
          <CoarButton variant="ghost" size="s" icon-start="trash-2" @click="plan.exceptions.splice(i, 1)">{{ t('action.remove') }}</CoarButton>
        </div>
        <IntervalList v-if="exception.intervals.length" v-model="exception.intervals" />
      </section>
    </div>
    <div>
      <CoarButton variant="secondary" size="s" icon-start="plus" @click="plan.exceptions.push({ from: '', until: '', intervals: [], note: '' })">{{ t('schedule.addException') }}</CoarButton>
    </div>

    <div class="fields">
      <CoarFormField :label="t('schedule.holidays')">
        <CoarSelect v-model="plan.publicHolidays" :options="holidays" :placeholder="t('schedule.holidaysUnknown')" clearable />
      </CoarFormField>
      <DateField v-model="plan.validFrom" :label="t('schedule.validFrom')" />
      <DateField v-model="plan.validUntil" :label="t('schedule.validUntil')" />
    </div>
  </div>
</template>

<style scoped>
.season {
  display: flex;
  flex-wrap: wrap;
  align-items: end;
  gap: 8px;
}

.day {
  display: grid;
  grid-template-columns: 1.75em minmax(0, auto);
  align-items: center;
  justify-content: start;
  justify-items: start;
  gap: 8px;
  padding: 6px 12px;
}

.hours {
  grid-column: 2;
}

.exception {
  display: grid;
  gap: 12px;
}

.fields {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: var(--coar-spacing-m);
}
</style>
