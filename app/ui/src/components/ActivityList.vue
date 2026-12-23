<script setup lang="ts">
import { CoarIcon } from '@cocoar/vue-ui';
import { useRoute } from 'vue-router';
import type { ActivityItem } from '../api/contracts';
import { activitySign } from '../domain/activity';
import { useText } from '../i18n';

/** What was done, and by whom. A name leads to everything that person did. */
defineProps<{
  items: ActivityItem[];
  /** The day stands above the list already. */
  sameDay?: boolean;
}>();

const route = useRoute();
const { named, time, ago, moment } = useText();
const by = (actor: string) => ({ name: 'activity', query: { ...(route.name === 'activity' && route.query), actor } });
</script>

<template>
  <ul>
    <li v-for="(item, i) in items" :key="i">
      <CoarIcon :name="activitySign(item.kind)" size="s" class="sign" />
      <div>
        <p>
          <strong>{{ named('history.action', item.kind) }}</strong>
          <template v-if="item.place">{{ ' ' }}<RouterLink :to="{ name: 'place', params: { id: item.place.id } }">{{ item.place.name }}</RouterLink></template>
        </p>
        <p v-if="item.note" class="muted note">{{ item.note }}</p>
      </div>
      <p class="muted by">
        <RouterLink :to="by(item.actor)">{{ item.actor }}</RouterLink>
        <time class="num" :datetime="item.at" :title="moment(item.at)">{{ sameDay ? time(item.at) : ago(item.at) }}</time>
      </p>
    </li>
  </ul>
</template>

<style scoped>
li {
  display: grid;
  grid-template-columns: 20px minmax(0, 1fr) auto;
  gap: 2px 12px;
  padding: 10px 0;
}

li + li {
  border-top: 1px solid var(--coar-border-neutral-tertiary);
}

.sign {
  align-self: start;
  margin-top: 4px;
  color: var(--coar-text-neutral-secondary);
}

p {
  overflow-wrap: anywhere;
}

.note {
  display: -webkit-box;
  overflow: hidden;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
}

.by {
  display: flex;
  gap: 4px 12px;
  text-align: end;
}

.by a {
  color: inherit;
  text-decoration: none;
}

.by a:hover {
  text-decoration: underline;
}

@container (max-width: 560px) {
  li {
    grid-template-columns: 20px minmax(0, 1fr);
  }

  .by {
    grid-column: 2;
    justify-content: space-between;
  }
}
</style>
