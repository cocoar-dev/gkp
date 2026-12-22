<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import type { Interval } from '../api/contracts';
import { readTime } from '../domain/schedule';
import { useText } from '../i18n';
import ShortField from './ShortField.vue';

const intervals = defineModel<Interval[]>({ required: true });
const { t } = useText();
</script>

<template>
  <div class="intervals">
    <div v-for="(interval, i) in intervals" :key="i" class="interval">
      <ShortField v-model="interval.from" :label="t('schedule.from')" :hint="t('form.problem.time')" :read="readTime" />
      <ShortField v-model="interval.until" :label="t('schedule.until')" :hint="t('form.problem.time')" :read="readTime" />
      <ShortField :model-value="interval.lastAdmission ?? ''" :label="t('schedule.lastAdmission')" hint="–" :read="readTime" optional @update:model-value="interval.lastAdmission = $event" />
      <CoarButton v-if="intervals.length > 1" variant="ghost" size="s" icon-start="x-circle" :aria-label="t('action.remove')" @click="intervals.splice(i, 1)" />
    </div>
    <div class="row">
      <CoarButton variant="ghost" size="xs" icon-start="plus" @click="intervals.push({ from: '', until: '' })">{{ t('schedule.addInterval') }}</CoarButton>
      <slot />
    </div>
  </div>
</template>

<style scoped>
.intervals {
  display: grid;
  gap: 8px;
}

.interval {
  display: flex;
  flex-wrap: wrap;
  align-items: end;
  gap: 8px;
}
</style>
