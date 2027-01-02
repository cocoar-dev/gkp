<script setup lang="ts">
import { CoarButton, CoarNotice, CoarSegmentedControl, CoarSelect, CoarSpinner, useDialog } from '@cocoar/vue-ui';
import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { api } from '../api/client';
import type { ChangeSchedule, RunInfo, RunsAnswer, ScheduleInfo } from '../api/contracts';
import RunRow from '../components/RunRow.vue';
import ScheduleDialog from '../components/ScheduleDialog.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import { allDay, here, inZone } from '../domain/fetch-hours';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { regionName, regionTitle } from '../regions';
import { sourceName } from '../session';

const route = useRoute();
const router = useRouter();
const dialog = useDialog();
const { t, language, counted, moment, date, ago } = useText();
const { describe, done, fail } = useFeedback();

const asked = (name: string) => computed(() => (typeof route.query[name] === 'string' ? route.query[name] : undefined));
const [region, source, show] = [asked('region'), asked('source'), asked('show')];
const narrowTo = (change: { region?: string; source?: string; show?: string }) => router.replace({ query: { ...route.query, ...change } });
const question = computed(() => ({ region: region.value, source: source.value, state: show.value === 'problems' ? 'failed,review,rejected' : undefined }));

const plan = useLoad(api.schedule);
// What goes on stands above the list already.
const PAST = 'published,review,outdated,rejected,failed';
const past = useLoad(() => api.runs({ state: PAST, ...withoutEmpty(question.value), limit: 20 }));
const older = shallowRef<RunsAnswer[]>([]);
const loadingMore = ref(false);

function withoutEmpty<T extends object>(from: T): Partial<T> {
  return Object.fromEntries(Object.entries(from).filter(([, value]) => value !== undefined)) as Partial<T>;
}

const reload = () => Promise.all([plan.reload(), past.reload()]);
void plan.reload();
watch(question, () => {
  past.data.value = null;
  older.value = [];
  void past.reload();
}, { immediate: true });

/** A run goes on without this page. Somebody who looks at it sees what becomes of it. */
let timer: ReturnType<typeof setTimeout> | undefined;
let before = '';
watch([plan.data, plan.error], () => {
  clearTimeout(timer);
  const current = plan.data.value?.current ?? [];
  // The list only has something new when one of them came to its end.
  const now = current.map(({ id }) => id).join();
  if (before && now !== before) void past.reload();
  before = now;
  timer = setTimeout(plan.reload, current.length ? 5_000 : 30_000);
});
onBeforeUnmount(() => clearTimeout(timer));

const error = computed(() => plan.error.value ?? past.error.value);
const toolMissing = computed(() => !!plan.data.value && !plan.data.value.tool?.present);
const title = (run: Pick<RunInfo, 'region'>) => regionTitle(run.region, language.value);
const isDue = (at: string) => new Date(at) <= new Date();

const schedules = computed(() => plan.data.value?.sources.map((schedule) => ({ schedule, local: inZone(schedule, here()) })) ?? []);
const filters = computed(() => (['all', 'problems'] as const).map((value) => ({ value, label: t(`runs.${value}`) })));
const sources = computed(() => schedules.value.map(({ schedule }) => ({ value: schedule.source, label: sourceName(schedule.source) })));

const answers = computed(() => (past.data.value ? [past.data.value, ...older.value] : []));
// A page that is loaded again may reach into the next one.
const runs = computed(() => [...new Map(answers.value.flatMap(({ items }) => items).map((run) => [run.id, run])).values()].sort((a, b) => b.id - a.id));
const next = computed(() => answers.value.at(-1)?.next);
const latest = computed(() => {
  const first = new Map<string, number>();
  for (const { id, source: from, region: of } of [...(plan.data.value?.current ?? []), ...runs.value]) {
    const key = `${from} ${of.key}`;
    first.set(key, Math.max(id, first.get(key) ?? 0));
  }
  return new Set(first.values());
});
const regionShown = computed(() => {
  if (!region.value) return '';
  const known = runs.value.find((run) => run.region.key === region.value);
  return known ? title(known) : regionName(region.value);
});

async function more(): Promise<void> {
  const mine = question.value;
  loadingMore.value = true;
  try {
    const answer = await api.runs({ state: PAST, ...withoutEmpty(mine), limit: 20, before: next.value! });
    // Somebody may have asked for something else in the meantime.
    if (mine === question.value) older.value = [...older.value, answer];
  } catch (reason) {
    fail(reason);
  } finally {
    loadingMore.value = false;
  }
}

const busy = ref(false);
async function run(action: () => Promise<unknown>, said: string): Promise<void> {
  if (busy.value) return;
  busy.value = true;
  try {
    await action();
    done(said);
  } catch (reason) {
    fail(reason);
  } finally {
    busy.value = false;
    await plan.reload();
  }
}

async function change(schedule: ScheduleInfo): Promise<void> {
  const name = sourceName(schedule.source);
  const wanted = await dialog.open<ChangeSchedule>(ScheduleDialog, { title: name, size: 's' }, { schedule }).result;
  if (wanted) await run(() => api.changeSchedule(schedule.source, wanted), t('runs.saved', { source: name }));
}

const pause = ({ source: key, days, from, until, zone, paused }: ScheduleInfo) =>
  run(() => api.changeSchedule(key, { days, from, until, zone, paused: !paused }), t(paused ? 'runs.resumedNow' : 'runs.pausedNow', { source: sourceName(key) }));

async function start(key: string, where?: string): Promise<void> {
  const name = sourceName(key);
  const sure = where || (await dialog.confirm({ title: t('runs.startTitle', { source: name }), message: t('runs.startText'), confirmText: t('runs.start'), cancelText: t('action.cancel') }).result);
  if (sure) await run(() => api.startRun(key, where), t('runs.started', { source: name }));
}
</script>

<template>
  <div class="page groups">
    <header class="group">
      <h1>{{ t('runs.title') }}</h1>
      <p class="muted">{{ t('runs.text') }}</p>
    </header>
    <StateMessage v-if="error && !(plan.data.value && past.data.value)" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!plan.data.value" :label="t('coar.ui.button.loading')" />
    <template v-else>
      <CoarNotice v-if="toolMissing" variant="warning" :label="t('regions.toolMissing')">
        {{ t('runs.toolMissingText') }}<template v-if="plan.data.value.tool">{{ ' ' }}{{ t('regions.toolSeen', { moment: ago(plan.data.value.tool.seenAt) }) }}</template>
      </CoarNotice>

      <div class="columns">
        <section class="group">
          <h2 class="section">{{ t('runs.now') }}</h2>
          <p v-if="!plan.data.value.current.length" class="muted">{{ t('runs.nothingNow') }}</p>
          <ul v-else class="rows" :aria-label="t('runs.now')">
            <RunRow v-for="item in plan.data.value.current" :key="item.id" :run="item" />
          </ul>
        </section>
        <section class="group">
          <h2 class="section">{{ t('runs.upcoming') }}</h2>
          <p v-if="!plan.data.value.upcoming.length" class="muted">{{ t('runs.nothingUpcoming') }}</p>
          <ol v-else :aria-label="t('runs.upcoming')">
            <li v-for="item in plan.data.value.upcoming" :key="`${item.source} ${item.region.key}`" class="next">
              <span>{{ sourceName(item.source) }} · {{ title(item) }}</span>
              <span class="muted num">{{ isDue(item.at) ? t('runs.soon') : t('runs.from', { moment: moment(item.at) }) }}</span>
            </li>
          </ol>
          <p v-if="plan.data.value.upcomingCount > plan.data.value.upcoming.length" class="muted">{{ counted('runs.more', plan.data.value.upcomingCount - plan.data.value.upcoming.length) }}</p>
        </section>
      </div>

      <section class="group">
        <h2 class="section">{{ t('runs.schedule') }}</h2>
        <ul class="schedules" :aria-label="t('runs.schedule')">
          <li v-for="{ schedule, local } in schedules" :key="schedule.source" class="record schedule">
            <h3>{{ sourceName(schedule.source) }}</h3>
            <p>{{ counted('runs.every', local.days) }}, {{ allDay(local) ? t('runs.allDay') : t('runs.hours', { from: local.from, until: local.until }) }}</p>
            <p v-if="schedule.paused"><StatusText tone="warning">{{ t('runs.paused') }}</StatusText></p>
            <p v-else class="muted num">{{ !schedule.nextAt ? t('runs.noNext') : isDue(schedule.nextAt) ? t('runs.nextSoon') : t('runs.next', { moment: moment(schedule.nextAt) }) }}</p>
            <p v-if="schedule.changedBy && schedule.changedAt" class="muted">{{ t('runs.changed', { name: schedule.changedBy, date: date(schedule.changedAt) }) }}</p>
            <div class="row actions">
              <CoarButton size="s" variant="tertiary" icon-start="pencil" :disabled="busy" @click="change(schedule)">{{ t('runs.change') }}</CoarButton>
              <CoarButton size="s" variant="tertiary" :disabled="busy" @click="pause(schedule)">{{ t(schedule.paused ? 'runs.resume' : 'runs.pause') }}</CoarButton>
              <CoarButton v-if="!schedule.paused" size="s" variant="tertiary" :disabled="busy" @click="start(schedule.source)">{{ t('runs.start') }}</CoarButton>
            </div>
          </li>
        </ul>
      </section>

      <section class="group">
        <h2 class="section">{{ t('runs.history') }}</h2>
        <div class="row">
          <CoarSegmentedControl :model-value="show === 'problems' ? 'problems' : 'all'" :options="filters" size="s" :aria-label="t('runs.show')" @update:model-value="(value) => narrowTo({ show: value === 'all' ? undefined : value })" />
          <div class="source">
            <CoarSelect :model-value="source ?? null" :options="sources" size="s" :placeholder="t('runs.allSources')" :aria-label="t('quality.source')" clearable @update:model-value="(value) => narrowTo({ source: value ?? undefined })" />
          </div>
          <CoarButton v-if="region" size="s" variant="secondary" icon-end="x" :aria-label="t('runs.everywhere', { name: regionShown })" @click="narrowTo({ region: undefined })">{{ regionShown }}</CoarButton>
        </div>
        <CoarSpinner v-if="!past.data.value" :label="t('coar.ui.button.loading')" />
        <StateMessage v-else-if="!runs.length" icon="calendar-clock" :title="t('runs.none')" :text="t('runs.noneText')" />
        <ul v-else class="rows" :aria-label="t('runs.history')">
          <RunRow v-for="item in runs" :key="item.id" :run="item" :latest="latest.has(item.id)" :busy="busy" @again="start(item.source, item.region.key)" />
        </ul>
        <div v-if="next" class="more">
          <CoarButton variant="secondary" size="s" :loading="loadingMore" @click="more">{{ t('runs.older') }}</CoarButton>
        </div>
      </section>
    </template>
  </div>
</template>

<style scoped>
.columns {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 340px), 1fr));
  gap: 26px 32px;
}

.next {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: 0 12px;
  padding: 6px 0;
}

.next + .next {
  border-top: 1px solid var(--coar-border-neutral-tertiary);
}

.schedules {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 300px), 1fr));
  gap: var(--coar-spacing-s);
}

.schedule {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 14px 16px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-secondary);
}

.actions {
  margin-top: auto;
  padding-top: 8px;
}

.source {
  width: 200px;
}

.more {
  text-align: center;
}
</style>
