<script setup lang="ts">
import { CoarButton, CoarCard, CoarLink, CoarSpinner, CoarTable } from '@cocoar/vue-ui';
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
  <div class="page groups">
    <h1>{{ t('quality.title') }}</h1>
    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <template v-else-if="data">
      <!-- Every other number on this page is a part of this one. -->
      <CoarCard borderless class="lead">
        <span>{{ t('quality.places') }}</span>
        <strong class="coar-title num">{{ number(data.places) }}</strong>
      </CoarCard>
      <dl class="totals">
        <div v-for="total in totals" :key="total.text">
          <dt>
            <CoarLink v-if="total.to" :to="total.to">{{ total.text }}</CoarLink>
            <template v-else>{{ total.text }}</template>
          </dt>
          <dd class="coar-heading num">{{ number(total.count) }}</dd>
        </div>
      </dl>

      <section class="group">
        <h2 class="section">{{ t('quality.coverage') }}</h2>
        <p v-if="!data.coverage.length" class="muted">{{ t('quality.noCoverage') }}</p>
        <div v-else class="scroll">
          <CoarTable separated class="coverage">
            <thead>
              <tr>
                <th scope="col">{{ t('quality.region') }}</th>
                <th scope="col">{{ t('quality.source') }}</th>
                <th scope="col">{{ t('quality.release') }}</th>
                <th scope="col" class="count">{{ t('quality.records') }}</th>
                <th scope="col">{{ t('quality.retrieved') }}</th>
                <td></td>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in data.coverage" :key="`${row.source}/${row.region}`">
                <th scope="row">{{ row.region }}</th>
                <td>{{ sourceName(row.source) }}</td>
                <td>{{ row.release }}</td>
                <td class="count num">{{ number(row.records) }}</td>
                <td>{{ day(row.retrievedAt) }}</td>
                <td class="count"><CoarButton size="xs" variant="tertiary" icon-start="map-pin" :to="{ name: 'discover', query: { area: row.bounds.join(',') } }">{{ t('quality.show') }}</CoarButton></td>
              </tr>
            </tbody>
          </CoarTable>
        </div>
      </section>

      <div class="columns">
        <section class="group">
          <h2 class="section">{{ t('quality.attributes') }}</h2>
          <p class="muted">{{ t('quality.attributesText') }}</p>
          <ShareBars :total="data.places" :items="data.attributes.map((a) => ({ name: named('attribute', a.key), count: a.count }))" />
        </section>
        <div class="groups">
          <section class="group">
            <h2 class="section">{{ t('quality.operating') }}</h2>
            <ShareBars :total="data.places" :items="data.operatingStatus.map((s) => ({ name: named('operating', s.key), count: s.count }))" />
          </section>
          <section class="group">
            <h2 class="section">{{ t('quality.categories') }}</h2>
            <ShareBars :total="data.places" :items="data.categories.map((c) => ({ name: categoryName(c.key), count: c.count }))" />
          </section>
        </div>
      </div>
    </template>
  </div>
</template>

<style scoped>
.lead {
  justify-self: start;
  min-width: min(100%, 240px);
}

.lead > * {
  display: block;
}

.totals {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: var(--coar-spacing-m);
}

.lead > span,
dt {
  color: var(--coar-text-neutral-secondary);
}

.scroll {
  overflow-x: auto;
}

.coverage {
  min-width: 44rem;
}

/* The table sets its cells to the start. Its class makes this rule win. */
.coverage .count {
  text-align: end;
}

.columns {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 340px), 1fr));
  gap: 26px 40px;
}
</style>
