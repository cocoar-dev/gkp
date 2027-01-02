<script setup lang="ts">
import { CoarButton, CoarIcon, CoarLink, CoarSpinner } from '@cocoar/vue-ui';
import { computed, onBeforeUnmount, onMounted } from 'vue';
import { api } from '../api/client';
import type { Concern, StateAnswer } from '../api/contracts';
import ActivityList from '../components/ActivityList.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { may } from '../session';

const { t, counted, number, moment, size } = useText();
const { describe } = useFeedback();
const { data, error, loading, reload } = useLoad(async () => {
  const [state, activity] = await Promise.all([api.state(), api.activity({ limit: 8 })]);
  return { state, activity };
});
onMounted(reload);

// Whoever comes back to this tab wants to know how it is now.
const comeBack = () => document.visibilityState === 'visible' && void reload();
document.addEventListener('visibilitychange', comeBack);
onBeforeUnmount(() => document.removeEventListener('visibilitychange', comeBack));

const has = (state: StateAnswer, ...concerns: Concern[]) => concerns.some((concern) => state.concerns.includes(concern));

/** What somebody should look after, each with what is known about it. */
const concerns = computed(() => {
  const state = data.value?.state;
  if (!state) return [];
  const { backup } = state;
  const succeeded = backup?.lastSuccessAt ? t('admin.state.lastSuccess', { moment: moment(backup.lastSuccessAt) }) : t('admin.state.noSuccess');
  return state.concerns.flatMap((concern): { title: string; text: string; to?: 'imports' | 'regions' }[] => {
    switch (concern) {
      case 'backup_missing':
        return [{ title: t('admin.concern.backupMissing'), text: t('admin.concern.backupMissingText') }];
      case 'backup_failed':
        return [{ title: t('admin.concern.backupFailed'), text: [backup?.note, succeeded].filter(Boolean).join(' ') }];
      case 'backup_overdue':
        return [{ title: t('admin.concern.backupOverdue'), text: succeeded }];
      case 'source_overdue':
        return state.sources
          .filter((source) => source.overdue)
          .map(({ name, region, ageDays }) => ({ title: t('admin.concern.sourceOverdue', { name, region, days: number(ageDays) }), text: t('admin.concern.sourceOverdueText'), to: 'regions' as const }));
      case 'sign_in_unavailable':
        return [{ title: t('admin.concern.signIn'), text: t('admin.concern.signInText') }];
      case 'import_waiting':
        return [{ title: t('admin.concern.importWaiting'), text: t('admin.concern.importWaitingText'), to: 'imports' }];
      case 'import_failed':
        return [{ title: t('admin.concern.importFailed'), text: t('admin.concern.importFailedText'), to: 'regions' }];
      case 'import_tool_missing':
        return [{ title: t('admin.concern.importToolMissing'), text: t('admin.concern.importToolMissingText'), to: 'regions' }];
      default:
        // A newer platform may know more.
        return [{ title: concern, text: '' }];
    }
  });
});

const checks = computed(() => {
  const state = data.value?.state;
  if (!state) return [];
  const { service, database, backup, signIn, sources, load } = state;
  return [
    { name: t('admin.state.service'), text: t('admin.state.serviceText', { version: service.version, moment: moment(service.startedAt) }) },
    { name: t('admin.state.database'), text: t('admin.state.databaseText', { version: database.version, size: size(database.sizeBytes), migration: database.migration }) },
    backup && !has(state, 'backup_failed', 'backup_overdue') && {
      name: t('admin.state.backup'),
      text: [moment(backup.finishedAt), backup.sizeBytes != null && size(backup.sizeBytes), backup.note].filter(Boolean).join(', '),
    },
    !has(state, 'sign_in_unavailable') && { name: t('admin.state.signIn'), text: t(signIn.kind === 'oidc' ? 'admin.state.signInAnswers' : 'admin.state.signInDevelopment') },
    sources.length && !has(state, 'source_overdue') && {
      name: t('admin.state.sources'),
      text: t('admin.state.sourcesText', { count: number(sources.length), days: number(Math.max(...sources.map((s) => s.ageDays))) }),
    },
    {
      name: t('admin.state.load'),
      text: [t('admin.state.loadText', { running: number(load.running), parallel: number(load.parallel) }), load.refused ? counted('admin.state.refused', load.refused) : t('admin.state.noneRefused')].join(', '),
    },
  ].filter((check) => check !== 0 && check !== false && check !== null);
});

const catalog = computed(() => {
  const state = data.value?.state;
  if (!state) return [];
  const { places, openReports, openReviews } = state.catalog;
  return [
    { name: t('quality.places'), count: places },
    { name: t('nav.reports'), count: openReports, to: may('edit') ? { name: 'reports' } : undefined },
    { name: t('quality.openReviews'), count: openReviews, to: may('edit') ? { name: 'reviews' } : undefined },
  ];
});
</script>

<template>
  <div class="page groups">
    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <template v-else-if="data">
      <h1>{{ concerns.length ? counted('admin.state.attention', concerns.length) : t('admin.state.fine') }}</h1>
      <ul v-if="concerns.length" class="rows" :aria-label="t('admin.state.concerns')">
        <li v-for="concern in concerns" :key="concern.title" class="record concern">
          <div>
            <h2><StatusText tone="warning">{{ concern.title }}</StatusText></h2>
            <p v-if="concern.text">{{ concern.text }}</p>
          </div>
          <CoarButton v-if="concern.to && may('publish')" size="s" variant="secondary" :to="{ name: concern.to }">{{ t(concern.to === 'imports' ? 'admin.concern.toImports' : 'admin.concern.toRegions') }}</CoarButton>
        </li>
      </ul>

      <div class="columns">
        <div class="groups">
          <section class="group">
            <h2 class="section">{{ t('admin.state.checked') }}</h2>
            <dl class="checks">
              <div v-for="check in checks" :key="check.name">
                <CoarIcon name="check" size="s" class="fine" />
                <dt>{{ check.name }}</dt>
                <dd>{{ check.text }}</dd>
              </div>
            </dl>
          </section>
          <section class="group">
            <h2 class="section">{{ t('admin.state.catalog') }}</h2>
            <dl class="totals">
              <div v-for="total in catalog" :key="total.name">
                <dt>
                  <CoarLink v-if="total.to" :to="total.to">{{ total.name }}</CoarLink>
                  <template v-else>{{ total.name }}</template>
                </dt>
                <dd class="coar-heading num">{{ number(total.count) }}</dd>
              </div>
            </dl>
          </section>
        </div>
        <section class="group latest">
          <h2 class="section">{{ t('admin.state.latest') }}</h2>
          <ActivityList :items="data.activity.items" />
          <div><CoarButton variant="ghost" size="s" :to="{ name: 'activity' }">{{ t('admin.state.allActivity') }}</CoarButton></div>
        </section>
      </div>
    </template>
  </div>
</template>

<style scoped>
.rows {
  --row-surface: var(--coar-background-neutral-primary);
}

.concern {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px 24px;
  padding: 14px 18px;
}

.columns {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 360px), 1fr));
  gap: 26px 48px;
}

.checks > div {
  display: grid;
  grid-template-columns: 20px 7.5rem minmax(0, 1fr);
  gap: 0 10px;
  padding: 10px 0;
}

.checks > div + div {
  border-top: 1px solid var(--coar-border-neutral-tertiary);
}

.fine {
  align-self: start;
  margin-top: 4px;
  color: var(--coar-text-semantic-success-bold);
}

.checks dt {
  font-weight: 600;
}

.checks dd {
  overflow-wrap: anywhere;
}

.totals {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(130px, 1fr));
  gap: var(--coar-spacing-m);
}

.totals dt {
  color: var(--coar-text-neutral-secondary);
}

.latest {
  container-type: inline-size;
}

@media (max-width: 700px) {
  .checks > div {
    grid-template-columns: 20px minmax(0, 1fr);
  }

  .checks dd {
    grid-column: 2;
  }
}
</style>
