<script setup lang="ts">
import { CoarNotice, CoarSpinner } from '@cocoar/vue-ui';
import { watch } from 'vue';
import { api } from '../api/client';
import type { PlaceProfile } from '../api/contracts';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import AttributeValue from './AttributeValue.vue';

const props = defineProps<{ place: PlaceProfile }>();

const { t, named, moment } = useText();
const { describe } = useFeedback();
const { data, error, loading, reload } = useLoad(() => api.history(props.place.id));
watch(() => [props.place.id, props.place.revision], reload, { immediate: true });
</script>

<template>
  <CoarNotice v-if="error" variant="error">{{ describe(error) }}</CoarNotice>
  <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
  <p v-else-if="!data?.length" class="muted">{{ t('history.empty') }}</p>
  <ol v-else class="stack">
    <li v-for="item in data" :key="item.revision" class="panel">
      <div class="row">
        <h2>{{ named('history.action', item.action) }}</h2>
        <span class="muted">{{ item.actor }} · {{ moment(item.at) }} · {{ t('place.revision', { revision: item.revision }) }}</span>
      </div>
      <p v-if="item.note">{{ item.note }}</p>
      <details v-if="item.changes.length">
        <summary class="muted">{{ item.changes.map((c) => named('attribute', c.attribute)).join(', ') }}</summary>
        <div v-for="change in item.changes" :key="change.attribute" class="change">
          <h3>{{ named('attribute', change.attribute) }}</h3>
          <div v-if="change.before != null">
            <span class="muted">{{ t('history.before') }}</span>
            <AttributeValue :attribute="change.attribute" :value="change.before" />
          </div>
          <div>
            <span class="muted">{{ t('history.after') }}</span>
            <AttributeValue :attribute="change.attribute" :value="change.after" />
          </div>
        </div>
      </details>
    </li>
  </ol>
</template>

<style scoped>
li {
  display: grid;
  gap: 6px;
}

summary {
  cursor: pointer;
}

.change {
  display: grid;
  gap: 4px;
  margin-top: 10px;
}

.change > div {
  display: grid;
  grid-template-columns: 5em minmax(0, 1fr);
}
</style>
