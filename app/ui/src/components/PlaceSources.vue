<script setup lang="ts">
import { CoarButton, CoarNotice, CoarSpinner, useDialog } from '@cocoar/vue-ui';
import { computed, watch } from 'vue';
import { api } from '../api/client';
import type { EntryInfo, PlaceProfile, PlaceSummary, RecordInfo } from '../api/contracts';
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

/** How the record came to this place. */
const link = ({ linkKind, confidence }: RecordInfo) =>
  [linkKind && t(`sources.link.${linkKind}`), confidence != null && t('sources.confidence', { value: percent(confidence) })].filter(Boolean).join(' · ');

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
  <div v-else-if="data" class="groups">
    <section class="group">
      <h2>{{ t('sources.entries') }}</h2>
      <p v-if="!current.length" class="muted">{{ t('sources.noEntries') }}</p>
      <ul v-else class="rows">
        <li v-for="entry in current" :key="entry.id" class="record entry">
          <h3>{{ named('attribute', entry.attribute) }}</h3>
          <AttributeValue :attribute="entry.attribute" :value="entry.value" />
          <SourceLine :source="entry.source" />
          <!-- An entry of a merged place counts for that place. -->
          <CoarButton v-if="entry.placeId === place.id" class="action" size="xs" variant="tertiary" :disabled="busy" @click="retract(entry)">{{ t('sources.retract') }}</CoarButton>
        </li>
      </ul>
      <details v-if="former.length">
        <summary class="muted">{{ t('sources.former', { count: former.length }) }}</summary>
        <ul class="rows former">
          <li v-for="entry in former" :key="entry.id" class="record entry">
            <h3>{{ named('attribute', entry.attribute) }}</h3>
            <AttributeValue :attribute="entry.attribute" :value="entry.value" />
            <SourceLine :source="entry.source" />
            <span class="muted">{{ t('sources.retracted', { name: entry.retractedBy ?? '' }) }}</span>
          </li>
        </ul>
      </details>
    </section>

    <section v-if="data.merged.length" class="group">
      <h2>{{ t('sources.merged') }}</h2>
      <div class="rows">
        <PlaceRow v-for="merged in data.merged" :key="merged.id" :place="merged">
          <CoarButton class="action" size="xs" variant="tertiary" :disabled="busy" @click="$emit('unmerge', merged)">{{ t('sources.unmerge') }}</CoarButton>
        </PlaceRow>
      </div>
    </section>

    <section class="group">
      <h2>{{ t('sources.records') }}</h2>
      <p v-if="!data.records.length" class="muted">{{ t('sources.noRecords') }}</p>
      <div v-else class="rows">
        <details v-for="record in data.records" :key="record.id" class="record">
          <summary>
            <strong>{{ record.sourceName }}</strong>
            <span class="muted"> · {{ record.externalId }} · {{ t('place.release', { release: record.release }) }}</span>
          </summary>
          <p v-if="record.linkKind || record.confidence != null" class="muted link">{{ link(record) }}</p>
          <p v-if="record.missing" class="muted">{{ t('sources.missing') }}</p>
          <dl>
            <template v-for="attribute in inOrder(Object.keys(record.claims))" :key="attribute">
              <dt>{{ named('attribute', attribute) }}</dt>
              <dd><AttributeValue :attribute="attribute" :value="record.claims[attribute]" /></dd>
            </template>
          </dl>
        </details>
      </div>
    </section>
  </div>
</template>

<style scoped>
.entry {
  display: grid;
  gap: 2px;
  justify-items: start;
}

.action {
  justify-self: start;
  margin-top: 6px;
}

.former {
  margin-top: 6px;
}

summary {
  overflow-wrap: anywhere;
}

.link {
  margin-top: 6px;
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
