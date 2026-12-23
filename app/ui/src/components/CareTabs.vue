<script setup lang="ts">
import { CoarSegmentedControl } from '@cocoar/vue-ui';
import { computed } from 'vue';
import { useRouter } from 'vue-router';
import { useText } from '../i18n';
import { openReports } from '../open-reports';

/** What waits for an editor. */
type Task = 'reports' | 'reviews';

defineProps<{ at: Task }>();

const router = useRouter();
const { t, number } = useText();
const tasks = computed<{ value: Task; label: string }[]>(() => [
  { value: 'reports', label: openReports.value ? t('reports.tabCount', { count: number(openReports.value) }) : t('nav.reports') },
  { value: 'reviews', label: t('nav.reviews') },
]);
</script>

<template>
  <CoarSegmentedControl :model-value="at" :options="tasks" :aria-label="t('nav.care')" @update:model-value="(name) => router.push({ name })" />
</template>
