<script setup lang="ts">
import { CoarButton, CoarNotice, CoarSpinner, CoarTag, useDialog } from '@cocoar/vue-ui';
import { computed, watch } from 'vue';
import { api } from '../api/client';
import type { EntryInfo, PlaceProfile, PlaceSummary } from '../api/contracts';
import { inOrder } from '../domain/attributes';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import AttributeValue from './AttributeValue.vue';
import PlaceRow from './PlaceRow.vue';
import SourceLine from './SourceLine.vue';

const props = defineProps<{ place: PlaceProfile; busy: boolean }>();
const emit = defineEmits<{ retract: [attribute: string]; unmerge: [place: PlaceSummary] }>();

const { t, named, percent } = useText();
const { describe } = useFeedback();
const dialog = useDialog();
const { data, error, loading, reload } = useLoad(() => api.sources(props.place.id));
watch(() => [props.place.id, props.place.revision], reload, { immediate: true });

const current = computed(() => data.value?.entries.filter((e) => !e.retractedRevision) ?? []);
const former = computed(() => data.value?.entries.filter((e) => e.retractedRevision) ?? []);

async function retract(entry: EntryInfo): Promise<void> {
  const yes = await dialog.confirm({
    title: t('sources.retractTitle'),
    message: `${named('attribute', entry.attribute)}. ${t('sources.retractText')}`,
    confirmText: t('sources.retract'),
    cancelText: t('action.cancel'),
  }).result;
  if (yes) emit('retract', entry.attribute);
}
</script>

<template>
  <CoarNotice v-if="error" variant="error">{{ describe(error) }}</CoarNotice>
  <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
  <div v-else-if="data" class="stack">
    <section class="panel stack">
      <h2>{{ t('sources.entries') }}</h2>
      <p v-if="!current.length" class="muted">{{ t('sources.noEntries') }}</p>
      <div v-for="entry in current" :key="entry.id" class="entry">
        <h3>{{ named('attribute', entry.attribute) }}</h3>
        <AttributeValue :attribute="entry.attribute" :value="entry.value" />
        <SourceLine :source="entry.source" />
        <!-- An entry of a merged place counts for that place. -->
        <CoarButton v-if="entry.placeId === place.id" size="xs" variant="secondary" :disabled="busy" @click="retract(entry)">{{ t('sources.retract') }}</CoarButton>
      </div>
      <details v-if="former.length">
        <summary class="muted">{{ t('sources.former', { count: former.length }) }}</summary>
        <div v-for="entry in former" :key="entry.id" class="entry former">
          <h3>{{ named('attribute', entry.attribute) }}</h3>
          <AttributeValue :attribute="entry.attribute" :value="entry.value" />
          <SourceLine :source="entry.source" />
          <span class="muted">{{ t('sources.retracted', { name: entry.retractedBy ?? '' }) }}</span>
        </div>
      </details>
    </section>

    <section v-if="data.merged.length" class="panel stack">
      <h2>{{ t('sources.merged') }}</h2>
      <PlaceRow v-for="merged in data.merged" :key="merged.id" :place="merged">
        <CoarButton class="unmerge" size="xs" variant="secondary" :disabled="busy" @click="$emit('unmerge', merged)">{{ t('sources.unmerge') }}</CoarButton>
      </PlaceRow>
    </section>

    <section class="panel stack">
      <h2>{{ t('sources.records') }}</h2>
      <p v-if="!data.records.length" class="muted">{{ t('sources.noRecords') }}</p>
      <details v-for="record in data.records" :key="record.id">
        <summary>
          <strong>{{ record.sourceName }}</strong>
          <span class="muted"> · {{ record.externalId }} · {{ t('place.release', { release: record.release }) }}</span>
        </summary>
        <div class="row facts">
          <CoarTag v-if="record.linkKind" size="s">{{ t(`sources.link.${record.linkKind}`) }}</CoarTag>
          <CoarTag v-if="record.confidence != null" size="s">{{ t('sources.confidence', { value: percent(record.confidence) }) }}</CoarTag>
        </div>
        <p v-if="record.missing" class="muted">{{ t('sources.missing') }}</p>
        <dl>
          <template v-for="attribute in inOrder(Object.keys(record.claims))" :key="attribute">
            <dt>{{ named('attribute', attribute) }}</dt>
            <dd><AttributeValue :attribute="attribute" :value="record.claims[attribute]" /></dd>
          </template>
        </dl>
      </details>
    </section>
  </div>
</template>

<style scoped>
.panel {
  gap: 12px;
}

.entry {
  display: grid;
  gap: 2px;
  justify-items: start;
  padding-bottom: 12px;
  border-bottom: 1px solid var(--coar-border-neutral-quaternary);
}

.entry button,
.unmerge {
  justify-self: start;
  margin-top: 6px;
}

.former {
  margin-top: 12px;
  opacity: 0.75;
}

summary {
  cursor: pointer;
  overflow-wrap: anywhere;
}

.facts {
  margin: 8px 0;
}

dl {
  display: grid;
  grid-template-columns: 8em minmax(0, 1fr);
  gap: 6px 12px;
  margin-top: 8px;
}

dt {
  color: var(--coar-text-neutral-secondary);
}
</style>
