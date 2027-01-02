<script setup lang="ts">
import { CoarButton, CoarNotice, CoarProgressBar, CoarSpinner, useDialog } from '@cocoar/vue-ui';
import { onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { api } from '../api/client';
import type { BatchInfo, BatchStatus, IntakeInfo } from '../api/contracts';
import BatchResults from '../components/BatchResults.vue';
import FindingList from '../components/FindingList.vue';
import NoteDialog from '../components/NoteDialog.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText, { type Tone } from '../components/StatusText.vue';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { forgetResults } from '../search-session';
import { sourceName } from '../session';

const { t, counted, moment } = useText();
const { describe, done, fail } = useFeedback();
const dialog = useDialog();
const { data, error, loading, reload } = useLoad(async () => {
  const [intake, batches] = await Promise.all([api.intake(), api.batches()]);
  return { intake, batches };
});
/** The delivery or batch a request is running for. */
const busy = ref<string | null>(null);
onMounted(reload);

const statusTone: Record<BatchStatus, Tone> = {
  checked: 'neutral',
  blocked: 'error',
  publishing: 'neutral',
  published: 'success',
  rejected: 'neutral',
};

// Publishing goes on in the platform, also without this page.
let timer: ReturnType<typeof setTimeout> | undefined;
const running = new Set<number>();
watch(data, (now) => {
  clearTimeout(timer);
  for (const batch of now?.batches ?? []) {
    if (batch.status === 'publishing') running.add(batch.id);
    else if (running.delete(batch.id)) finished(batch);
  }
  if (running.size) timer = setTimeout(reload, 2000);
});
// One failed request must not stop the watching.
watch(error, (failed) => {
  if (failed && running.size) timer = setTimeout(reload, 5000);
});
onBeforeUnmount(() => clearTimeout(timer));

function finished(batch: BatchInfo): void {
  if (batch.status !== 'published') return;
  done(t('imports.published'));
  forgetResults();
}

async function run(key: string, action: () => Promise<unknown>): Promise<void> {
  if (busy.value) return;
  busy.value = key;
  try {
    await action();
  } catch (reason) {
    fail(reason);
  } finally {
    busy.value = null;
    await reload();
  }
}

const seal = (intake: IntakeInfo) => run(`intake-${intake.id}`, () => api.seal(intake.id));

async function publish(batch: BatchInfo): Promise<void> {
  const force = batch.status === 'blocked';
  const text = t('imports.publishText', { records: counted('imports.records', batch.records), source: sourceName(batch.source), region: batch.region });
  const yes = await dialog.confirm({
    title: t(force ? 'imports.force' : 'imports.publish'),
    message: force ? t('imports.forceText') : text,
    confirmText: t(force ? 'imports.force' : 'imports.publish'),
    cancelText: t('action.cancel'),
    confirmVariant: force ? 'danger' : 'primary',
  }).result;
  if (yes) await run(`batch-${batch.id}`, () => api.publish(batch.id, force));
}

async function reject(batch: BatchInfo): Promise<void> {
  const note = await dialog.open<string>(NoteDialog, { title: t('imports.reject'), size: 's' }, { text: t('imports.rejectText'), action: t('imports.reject'), danger: true }).result;
  if (note !== undefined) await run(`batch-${batch.id}`, () => api.reject(batch.id, note || null));
}
</script>

<template>
  <div class="page groups">
    <h1>{{ t('imports.title') }}</h1>
    <StateMessage v-if="error && !data" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <template v-else-if="data">
      <section class="group">
        <h2 class="section">{{ t('imports.intake') }}</h2>
        <p v-if="!data.intake.length" class="muted">{{ t('imports.noIntake') }}</p>
        <ul v-else class="rows">
          <li v-for="intake in data.intake" :key="intake.id" class="record item">
            <div>
              <h3>{{ sourceName(intake.source) }} · {{ intake.region }}</h3>
              <p>{{ t('place.release', { release: intake.release }) }}<template v-if="intake.records != null"> · {{ counted('imports.records', intake.records) }}</template></p>
              <p class="muted">{{ t('imports.retrieved') }} {{ moment(intake.retrievedAt) }} · {{ intake.tool }}</p>
            </div>
            <CoarButton v-if="intake.complete" size="s" icon-start="clipboard-check" :loading="busy === `intake-${intake.id}`" :disabled="busy !== null" @click="seal(intake)">{{ t('imports.seal') }}</CoarButton>
            <StatusText v-else tone="warning">{{ t('imports.incomplete') }}</StatusText>
          </li>
        </ul>
      </section>

      <section class="group">
        <h2 class="section">{{ t('imports.batches') }}</h2>
        <p v-if="!data.batches.length" class="muted">{{ t('imports.noBatches') }}</p>
        <ul v-else class="rows">
          <li v-for="batch in data.batches" :key="batch.id" class="record batch">
            <div class="item">
              <div>
                <h3>{{ sourceName(batch.source) }} · {{ batch.region }}</h3>
                <p>{{ t('place.release', { release: batch.release }) }} · {{ counted('imports.records', batch.records) }}</p>
                <p class="muted">{{ t('imports.sealed', { name: batch.sealedBy, date: moment(batch.sealedAt) }) }}</p>
              </div>
              <StatusText :tone="statusTone[batch.status]">{{ t(`imports.status.${batch.status}`) }}</StatusText>
            </div>
            <CoarProgressBar v-if="batch.status === 'publishing'" indeterminate size="s" :label="t('imports.status.publishing')" />
            <CoarNotice v-if="batch.failure" variant="error" :label="t('imports.failed')">{{ batch.failure }}</CoarNotice>
            <template v-if="batch.status === 'checked' || batch.status === 'blocked'">
              <FindingList :findings="batch.findings" />
              <div class="row">
                <CoarButton size="s" :variant="batch.status === 'blocked' ? 'danger' : 'primary'" icon-start="upload" :disabled="busy !== null" @click="publish(batch)">
                  {{ t(batch.status === 'blocked' ? 'imports.force' : 'imports.publish') }}
                </CoarButton>
                <CoarButton size="s" variant="tertiary" :disabled="busy !== null" @click="reject(batch)">{{ t('imports.reject') }}</CoarButton>
              </div>
            </template>
            <BatchResults v-if="batch.result" :result="batch.result" />
          </li>
        </ul>
      </section>
    </template>
  </div>
</template>

<style scoped>
.item {
  display: flex;
  flex-wrap: wrap;
  align-items: start;
  justify-content: space-between;
  gap: 12px;
}

.batch {
  display: grid;
  gap: 10px;
}
</style>
