<script setup lang="ts">
import { CoarButton, CoarProgressBar } from '@cocoar/vue-ui';
import { computed } from 'vue';
import type { RegionInfo, RegionSource } from '../api/contracts';
import { regionStatusTone } from '../domain/region-status';
import { useText } from '../i18n';
import { sourceName } from '../session';
import StatusText from './StatusText.vue';

/** One region: what is there of it, what comes next, and the choice to keep it up to date. */
const props = defineProps<{ region: RegionInfo; title: string; busy: boolean }>();
const emit = defineEmits<{ close: []; turn: [on: boolean]; refresh: [] }>();

const { t, language, counted, date } = useText();
const country = computed(() => (props.region.part && props.region.countries[0] ? new Intl.DisplayNames(language.value, { type: 'region' }).of(props.region.countries[0]) : null));

function dates({ state, retrievedAt, dueAt }: RegionSource): string {
  const next = dueAt && new Date(dueAt) > new Date() ? t(state === 'failed' ? 'regions.retry' : 'regions.next', { date: date(dueAt) }) : null;
  const text = [retrievedAt && t('regions.fetched', { date: date(retrievedAt) }), next].filter(Boolean).join(', ');
  return text.charAt(0).toLocaleUpperCase(language.value) + text.slice(1);
}
</script>

<template>
  <div><CoarButton variant="ghost" size="s" icon-start="arrow-left" @click="emit('close')">{{ t('regions.all') }}</CoarButton></div>
  <header class="group">
    <h1>{{ title }}</h1>
    <p v-if="country" class="muted">{{ country }}</p>
    <p><StatusText :tone="regionStatusTone[region.state]">{{ t(`regions.state.${region.state}`) }}</StatusText></p>
  </header>
  <p v-if="!region.offered">{{ t('regions.notOffered') }}</p>
  <p v-else-if="!region.on && !region.sources.length">{{ t('regions.availableText') }}</p>
  <div v-if="region.offered || region.on" class="row">
    <CoarButton v-if="!region.on" icon-start="refresh-cw" :loading="busy" @click="emit('turn', true)">{{ t('regions.turnOn') }}</CoarButton>
    <template v-else>
      <CoarButton size="s" variant="secondary" icon-start="download" :disabled="busy || region.state === 'running'" @click="emit('refresh')">{{ t('regions.refresh') }}</CoarButton>
      <CoarButton size="s" variant="tertiary" :disabled="busy" @click="emit('turn', false)">{{ t('regions.turnOff') }}</CoarButton>
    </template>
  </div>
  <section v-if="region.sources.length" class="group">
    <h2 class="section">{{ t('regions.sources') }}</h2>
    <ul :aria-label="t('regions.sources')">
      <li v-for="source in region.sources" :key="source.source" class="source">
        <h3>{{ sourceName(source.source) }}</h3>
        <StatusText v-if="region.on || source.state !== 'current'" :tone="regionStatusTone[source.state]">{{ t(`regions.source.${source.state}`) }}</StatusText>
        <p v-if="source.records != null" class="num">{{ counted('regions.places', source.records) }}</p>
        <p v-if="dates(source)" class="muted">{{ dates(source) }}</p>
        <p v-if="source.failure" class="muted failure">{{ source.failure }}</p>
        <CoarProgressBar v-if="source.state === 'running' || source.state === 'publishing'" indeterminate size="s" :label="t(`regions.source.${source.state}`)" />
        <div v-if="source.state === 'review'"><CoarButton size="s" :to="{ name: 'imports' }">{{ t('regions.decide') }}</CoarButton></div>
      </li>
    </ul>
  </section>
  <p v-if="region.on || region.offered && region.sources.length"><RouterLink :to="{ name: 'runs', query: { region: region.key } }">{{ t('runs.ofRegion') }}</RouterLink></p>
  <p v-if="region.on && region.chosenBy && region.chosenAt" class="muted">{{ t('regions.chosen', { name: region.chosenBy, date: date(region.chosenAt) }) }}</p>
</template>

<style scoped>
.source {
  display: grid;
  gap: 4px;
  padding: 12px 0;
  border-top: 1px solid var(--coar-border-neutral-tertiary);
}

.failure {
  overflow-wrap: anywhere;
}
</style>
