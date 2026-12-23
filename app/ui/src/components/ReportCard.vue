<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import { computed } from 'vue';
import type { ReportDecision, ReportInfo } from '../api/contracts';
import { useText } from '../i18n';
import { may } from '../session';
import StatusText, { type Tone } from './StatusText.vue';

/** What somebody noticed about a place and what became of it. The names are only there for editors. */
const props = defineProps<{
  report: ReportInfo;
  /** Names the place, where the page is not about it already. */
  named?: boolean;
  /** Offers what an editor can do with it. */
  actions?: boolean;
  busy?: boolean;
}>();
defineEmits<{ close: []; settle: []; decline: []; reopen: [] }>();

const { t, ago } = useText();
const open = computed(() => props.report.status === 'open');
const about = computed(() => [may('edit') && props.report.reportedBy, ago(props.report.reportedAt), open.value && !may('edit') && t('reports.waiting')].filter(Boolean).join(', '));
const tones: Record<ReportDecision['status'], Tone> = { open: 'neutral', done: 'success', declined: 'neutral' };
const outcome = (decision: ReportDecision) =>
  `${t(`reports.status.${decision.status}`)}${decision.by ? ` ${t('reports.by', { name: decision.by })}` : ''}, ${ago(decision.at)}`;
</script>

<template>
  <article class="report" :aria-label="named ? report.place.name : t('reports.about', { topic: t(`reports.topic.${report.topic}`) })">
    <div class="words">
      <h2 v-if="named" class="place-name"><RouterLink :to="{ name: 'place', params: { id: report.place.id } }">{{ report.place.name }}</RouterLink></h2>
      <component :is="named ? 'strong' : 'h2'">{{ named ? t(`reports.topic.${report.topic}`) : t('reports.about', { topic: t(`reports.topic.${report.topic}`) }) }}</component>
      <p v-if="report.text" class="said">{{ t('reports.said', { text: report.text }) }}</p>
      <p class="muted">{{ about }}</p>
      <p v-if="open && may('edit') && report.placeChanged"><StatusText>{{ t('reports.placeChanged') }}</StatusText></p>
      <template v-for="(decision, i) in report.decisions" :key="i">
        <p><StatusText :tone="tones[decision.status]">{{ outcome(decision) }}</StatusText></p>
        <p v-if="decision.note" class="said">{{ t('reports.answered', { text: decision.note }) }}</p>
      </template>
    </div>
    <div v-if="actions" class="row acts">
      <template v-if="open">
        <CoarButton v-if="report.topic !== 'closed'" size="s" :to="{ name: 'edit', params: { id: report.place.id }, query: { report: report.id } }">{{ t('reports.fix') }}</CoarButton>
        <CoarButton v-else-if="report.place.operatingStatus !== 'permanently_closed'" size="s" :disabled="busy" @click="$emit('close')">{{ t('reports.close') }}</CoarButton>
        <CoarButton size="s" variant="secondary" :disabled="busy" @click="$emit('settle')">{{ t('reports.settle') }}</CoarButton>
        <CoarButton size="s" variant="ghost" :disabled="busy" @click="$emit('decline')">{{ t('reports.decline') }}</CoarButton>
      </template>
      <CoarButton v-else size="s" variant="ghost" :disabled="busy" @click="$emit('reopen')">{{ t('reports.reopen') }}</CoarButton>
    </div>
  </article>
</template>

<style scoped>
.report {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 14px 24px;
  padding: 18px 24px;
}

.words {
  display: grid;
  flex: 1 1 320px;
  gap: 3px;
  min-width: 0;
}

.place-name {
  font-size: 20px;
}

.place-name a {
  color: inherit;
  text-decoration: none;
}

.place-name a:hover {
  color: var(--coar-text-accent-primary);
  text-decoration: underline;
}

.said {
  max-width: 62ch;
  overflow-wrap: anywhere;
  white-space: pre-line;
}

.acts {
  gap: 6px;
}

@media (max-width: 700px) {
  .report {
    padding: 16px;
  }
}
</style>
