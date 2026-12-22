<script setup lang="ts">
import { CoarButton, CoarSpinner, CoarTable } from '@cocoar/vue-ui';
import { computed, onMounted } from 'vue';
import { api } from '../api/client';
import ShareBars from '../components/ShareBars.vue';
import StateMessage from '../components/StateMessage.vue';
import { useCategoryName } from '../components/category-name';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { session } from '../session';

const { t, named, number, day } = useText();
const { describe } = useFeedback();
const categoryName = useCategoryName();
const { data, error, loading, reload } = useLoad(api.quality);
onMounted(reload);

const totals = computed(() => {
  const q = data.value;
  if (!q) return [];
  return [
    { text: t('quality.places'), count: q.places },
    { text: t('quality.curated'), count: q.curated },
    { text: t('quality.conflicts'), count: q.withConflicts },
    { text: t('quality.openReviews'), count: q.openReviews, to: { name: 'reviews' } },
    { text: t('quality.withdrawn'), count: q.withdrawn },
    { text: t('quality.merged'), count: q.merged },
  ];
});
const sourceName = (key: string) => session.reference.sources.find((s) => s.key === key)?.name ?? key;
</script>

<template>
  <div class="page stack">
    <h1>{{ t('quality.title') }}</h1>
    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <template v-else-if="data">
      <dl class="totals">
        <div v-for="total in totals" :key="total.text" class="panel">
          <dt>
            <RouterLink v-if="total.to" :to="total.to">{{ total.text }}</RouterLink>
            <template v-else>{{ total.text }}</template>
          </dt>
          <dd>{{ number(total.count) }}</dd>
        </div>
      </dl>

      <section class="panel stack">
        <h2>{{ t('quality.coverage') }}</h2>
        <p v-if="!data.coverage.length" class="muted">{{ t('quality.noCoverage') }}</p>
        <div v-else class="scroll">
          <CoarTable variant="plain">
            <thead>
              <tr>
                <th>{{ t('quality.region') }}</th>
                <th>{{ t('quality.source') }}</th>
                <th>{{ t('quality.release') }}</th>
                <th>{{ t('quality.records') }}</th>
                <th>{{ t('quality.retrieved') }}</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in data.coverage" :key="`${row.source}/${row.region}`">
                <td>{{ row.region }}</td>
                <td>{{ sourceName(row.source) }}</td>
                <td>{{ row.release }}</td>
                <td>{{ number(row.records) }}</td>
                <td>{{ day(row.retrievedAt) }}</td>
                <td><CoarButton size="xs" variant="ghost" icon-start="map-pin" :to="{ name: 'discover', query: { area: row.bounds.join(',') } }">{{ t('quality.show') }}</CoarButton></td>
              </tr>
            </tbody>
          </CoarTable>
        </div>
      </section>

      <div class="columns">
        <section class="panel stack">
          <div>
            <h2>{{ t('quality.attributes') }}</h2>
            <p class="muted">{{ t('quality.attributesText') }}</p>
          </div>
          <ShareBars :total="data.places" :items="data.attributes.map((a) => ({ name: named('attribute', a.key), count: a.count }))" />
        </section>
        <div class="stack">
          <section class="panel stack">
            <h2>{{ t('quality.operating') }}</h2>
            <ShareBars :total="data.places" :items="data.operatingStatus.map((s) => ({ name: named('operating', s.key), count: s.count }))" />
          </section>
          <section class="panel stack">
            <h2>{{ t('quality.categories') }}</h2>
            <ShareBars :total="data.places" :items="data.categories.map((c) => ({ name: categoryName(c.key), count: c.count }))" />
          </section>
        </div>
      </div>
    </template>
  </div>
</template>

<style scoped>
.totals {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: 12px;
}

.totals .panel {
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: 4px;
}

dt {
  color: var(--coar-text-neutral-secondary);
}

dd {
  font: 600 26px/1.2 var(--coar-font-family-title);
}

.scroll {
  overflow-x: auto;
}

.columns {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 340px), 1fr));
  gap: 16px;
}
</style>
