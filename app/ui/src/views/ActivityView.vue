<script setup lang="ts">
import { CoarButton, CoarSegmentedControl, CoarSpinner } from '@cocoar/vue-ui';
import { computed, ref, shallowRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { api } from '../api/client';
import type { ActivityAnswer, ActivityItem } from '../api/contracts';
import ActivityList from '../components/ActivityList.vue';
import StateMessage from '../components/StateMessage.vue';
import { type ActivityTopic, activityTopics, isActivityTopic } from '../domain/activity';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';

const route = useRoute();
const router = useRouter();
const { t, dayTitle } = useText();
const { describe, fail } = useFeedback();

const topic = computed(() => (isActivityTopic(route.query.topic) ? route.query.topic : 'all'));
const actor = computed(() => (typeof route.query.actor === 'string' ? route.query.actor : undefined));
const topics = computed(() => (['all', ...(Object.keys(activityTopics) as ActivityTopic[])] as const).map((value) => ({ value, label: t(`admin.activity.topic.${value}`) })));
const question = computed(() => ({ kind: topic.value === 'all' ? undefined : activityTopics[topic.value].join(','), actor: actor.value }));
const narrowTo = (change: { topic?: string; actor?: string }) => router.replace({ query: { ...route.query, ...change } });

const { data, error, loading, reload } = useLoad(() => api.activity(question.value));
const older = shallowRef<ActivityAnswer[]>([]);
const loadingMore = ref(false);
watch(question, () => {
  data.value = null;
  older.value = [];
  void reload();
}, { immediate: true });

const answers = computed(() => (data.value ? [data.value, ...older.value] : []));
const next = computed(() => answers.value.at(-1)?.next);
const days = computed(() => {
  const byDay = new Map<string, ActivityItem[]>();
  for (const item of answers.value.flatMap((answer) => answer.items)) {
    const day = dayTitle(item.at);
    byDay.set(day, [...(byDay.get(day) ?? []), item]);
  }
  return byDay;
});

async function more(): Promise<void> {
  const asked = question.value;
  loadingMore.value = true;
  try {
    const answer = await api.activity({ ...asked, before: next.value! });
    // Somebody may have asked for something else in the meantime.
    if (asked === question.value) older.value = [...older.value, answer];
  } catch (reason) {
    fail(reason);
  } finally {
    loadingMore.value = false;
  }
}
</script>

<template>
  <div class="page groups">
    <h1>{{ t('admin.page.activity') }}</h1>
    <div class="row filters">
      <CoarSegmentedControl :model-value="topic" :options="topics" :aria-label="t('admin.activity.show')" @update:model-value="(value) => narrowTo({ topic: value === 'all' ? undefined : value })" />
      <CoarButton v-if="actor" size="s" variant="secondary" icon-end="x" :aria-label="t('admin.activity.everybody', { name: actor })" @click="narrowTo({ actor: undefined })">{{ t('admin.activity.only', { name: actor }) }}</CoarButton>
    </div>
    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <StateMessage v-else-if="data && !data.items.length" icon="history" :title="t('admin.activity.empty')" />
    <section v-for="[day, items] in days" :key="day" class="group">
      <h2 class="section">{{ day }}</h2>
      <ActivityList :items="items" same-day />
    </section>
    <div v-if="next" class="more">
      <CoarButton variant="secondary" size="s" :loading="loadingMore" @click="more">{{ t('admin.activity.more') }}</CoarButton>
    </div>
  </div>
</template>

<style scoped>
.filters > :first-child {
  max-width: 100%;
  overflow-x: auto;
}

.group {
  container-type: inline-size;
}

.more {
  text-align: center;
}
</style>
