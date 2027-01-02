<script setup lang="ts">
import { CoarButton, CoarProgressBar } from '@cocoar/vue-ui';
import { computed } from 'vue';
import type { RunInfo, RunState } from '../api/contracts';
import { useText } from '../i18n';
import { regionTitle } from '../regions';
import { sourceName } from '../session';
import BatchResults from './BatchResults.vue';
import FindingList from './FindingList.vue';
import StatusText, { type Tone } from './StatusText.vue';

/** One import the service asked for: when, how long, and what became of it. */
const props = defineProps<{ run: RunInfo; /** Nothing newer came of it, so that trying again makes sense. */ latest?: boolean; busy?: boolean }>();
const emit = defineEmits<{ again: [] }>();

const { t, language, counted, moment, duration } = useText();
const tones: Record<RunState, Tone> = { waiting: 'neutral', running: 'neutral', publishing: 'neutral', published: 'success', review: 'warning', outdated: 'neutral', rejected: 'neutral', failed: 'error' };
const facts = computed(() => {
  const { startedAt, finishedAt, createdAt, records, release, state } = props.run;
  return [
    moment(startedAt ?? createdAt),
    startedAt && (finishedAt ? t('runs.took', { duration: duration(startedAt, finishedAt) }) : state === 'running' && t('runs.since', { duration: duration(startedAt, new Date()) })),
    records != null && counted('imports.records', records),
    release && t('place.release', { release }),
  ].filter(Boolean).join(' · ');
});
const hasDetails = computed(() => !!(props.run.result || props.run.findings.length || props.run.report.length));
const goesOn = computed(() => props.run.state === 'running' || props.run.state === 'publishing');
</script>

<template>
  <li class="record run">
    <div class="head">
      <h3>{{ sourceName(run.source) }} · <RouterLink :to="{ name: 'regions', query: { region: run.region.key } }">{{ regionTitle(run.region, language) }}</RouterLink></h3>
      <StatusText :tone="tones[run.state]">{{ t(`runs.state.${run.state}`) }}</StatusText>
    </div>
    <p class="muted num">{{ facts }}</p>
    <CoarProgressBar v-if="goesOn" indeterminate size="s" :label="t(`runs.state.${run.state}`)" />
    <p v-if="run.failure" class="failure">{{ run.failure }}</p>
    <div v-if="run.state === 'review' || (run.state === 'failed' && latest)">
      <CoarButton v-if="run.state === 'review'" size="s" :to="{ name: 'imports' }">{{ t('regions.decide') }}</CoarButton>
      <CoarButton v-else size="s" variant="tertiary" icon-start="refresh-cw" :disabled="busy" @click="emit('again')">{{ t('runs.again') }}</CoarButton>
    </div>
    <details v-if="hasDetails">
      <summary class="muted">{{ t('runs.details') }}</summary>
      <div class="stack details">
        <BatchResults v-if="run.result" :result="run.result" />
        <FindingList v-if="run.batch" :findings="run.findings" />
        <div v-if="run.report.length" class="group">
          <h4 class="muted">{{ t('runs.report') }}</h4>
          <ul lang="en">
            <li v-for="line in run.report" :key="line" class="line">{{ line }}</li>
          </ul>
        </div>
      </div>
    </details>
  </li>
</template>

<style scoped>
.run {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 4px;
}

.head {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: 2px 12px;
}

h3 a {
  color: inherit;
  text-decoration: none;
}

h3 a:hover {
  text-decoration: underline;
}

h4 {
  margin: 0;
  font-weight: 400;
}

.failure,
.line {
  overflow-wrap: anywhere;
}

/* The tool sets in what belongs to the line above. */
.line {
  white-space: pre-wrap;
}

.details {
  padding: 8px 0 4px;
}
</style>
