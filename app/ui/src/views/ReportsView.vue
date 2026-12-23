<script setup lang="ts">
import { CoarButton, CoarSpinner } from '@cocoar/vue-ui';
import { computed, watch } from 'vue';
import { useRoute } from 'vue-router';
import { api } from '../api/client';
import CareTabs from '../components/CareTabs.vue';
import ReportCard from '../components/ReportCard.vue';
import StateMessage from '../components/StateMessage.vue';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { useReportActions } from '../report-actions';
import { may } from '../session';

/** What waits for an editor, or for everybody else what became of the own reports. */
const LIMIT = 100;

const route = useRoute();
const { t, number } = useText();
const { describe } = useFeedback();
const editor = computed(() => may('edit'));
const decided = computed(() => route.query.show === 'decided');
const { data, error, loading, reload } = useLoad(() => api.reports({ status: !editor.value ? undefined : decided.value ? 'done,declined' : 'open', limit: LIMIT }));
watch(decided, () => {
  data.value = null;
  void reload();
}, { immediate: true });
const { busy, close, settle, decline, reopen } = useReportActions(reload);
const title = computed(() => t(!editor.value ? 'reports.mine' : decided.value ? 'reports.decidedTitle' : 'reports.title'));
</script>

<template>
  <div class="page">
    <div class="head">
      <h1>{{ title }}</h1>
      <CareTabs v-if="editor" at="reports" />
    </div>
    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <StateMessage v-else-if="data && !data.items.length" icon="check-circle-2" :title="t('reports.empty')" :text="t(editor ? 'reports.emptyText' : 'reports.emptyMine')" />
    <ul v-else-if="data" class="rows" :aria-label="title">
      <li v-for="report in data.items" :key="report.id">
        <ReportCard :report="report" named :actions="editor" :busy="busy" @close="close(report)" @settle="settle(report)" @decline="decline(report)" @reopen="reopen(report)" />
      </li>
    </ul>
    <p v-if="data && data.items.length === LIMIT" class="muted more">{{ t('reports.truncated', { count: number(LIMIT) }) }}</p>
    <div v-if="editor" class="more">
      <CoarButton variant="ghost" size="s" :to="{ name: 'reports', query: decided ? {} : { show: 'decided' } }">{{ t(decided ? 'reports.showOpen' : 'reports.showDecided') }}</CoarButton>
    </div>
  </div>
</template>

<style scoped>
.head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px 24px;
  margin-bottom: 24px;
}

h1 {
  font-size: var(--title-page);
}

.rows {
  --row-surface: var(--coar-background-neutral-primary);
}

.more {
  margin-top: 16px;
  text-align: center;
}
</style>
