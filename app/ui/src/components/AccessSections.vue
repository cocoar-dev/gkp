<script setup lang="ts">
import { CoarAvatar, CoarButton, CoarIcon, CoarSpinner, CoarTable, useDialog } from '@cocoar/vue-ui';
import { computed, onMounted, ref } from 'vue';
import { api } from '../api/client';
import type { CallerInfo, Connection } from '../api/contracts';
import { clientName, initials } from '../domain/names';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { narrow } from '../preferences';
import StateMessage from './StateMessage.vue';

/** Who has access, as the provider of the sign-in says it, beside those who already used it. */
const props = defineProps<{ callers: CallerInfo[] }>();
const { t, ago, day, moment } = useText();
const { describe, done, fail } = useFeedback();
const dialog = useDialog();
const { data, error, loading, reload } = useLoad(api.directory);
onMounted(reload);

const waiting = computed(() => data.value?.members.filter((member) => !props.callers.some((caller) => caller.id === member.id)) ?? []);
const names = computed(() => new Map([...props.callers.map((caller) => [caller.id, caller.name] as const), ...(data.value?.members.map((member) => [member.id, member.name] as const) ?? [])]));
const nameOf = (connection: Connection) => names.value.get(connection.caller) ?? connection.caller;
const clientOf = (connection: Connection) => (connection.client ? clientName(connection.client) : t('admin.access.unnamed'));
const lastOf = (connection: Connection) => (connection.lastAt ? ago(connection.lastAt) : t('admin.access.unused'));
/** The service only knows who was here since it counts. That began before the first one it saw. */
const since = computed(() => props.callers.map((caller) => caller.firstAt).sort()[0]);

const ending = ref<string | null>(null);
async function disconnect(connection: Connection): Promise<void> {
  const what = { client: clientOf(connection), name: nameOf(connection) };
  const sure = await dialog.confirm({
    title: t('admin.access.sure'),
    message: t('admin.access.sureText', what),
    confirmText: t('admin.access.disconnect'),
    cancelText: t('action.cancel'),
    confirmVariant: 'danger',
  });
  if (!sure) return;
  ending.value = connection.id;
  try {
    await api.disconnect(connection.id);
    done(t('admin.access.disconnected'));
    await reload();
  } catch (reason) {
    fail(reason);
  } finally {
    ending.value = null;
  }
}
</script>

<template>
  <StateMessage v-if="error" icon="triangle-alert" :title="t('admin.access.failed')" :text="describe(error)">
    <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
  </StateMessage>
  <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
  <template v-else-if="data">
    <section v-if="waiting.length" class="group" aria-labelledby="access-waiting">
      <h2 id="access-waiting" class="section">{{ t('admin.access.waiting') }}</h2>
      <p class="muted">{{ since ? t('admin.access.waitingSince', { day: day(since) }) : t('admin.access.waitingText') }}</p>
      <ul class="who">
        <li v-for="member in waiting" :key="member.id">
          <CoarAvatar v-if="member.kind === 'person'" shape="square" :name="member.name" :initials="initials(member.name)" size="s" />
          <CoarIcon v-else name="server" size="m" />
          {{ member.name }}
        </li>
      </ul>
    </section>

    <section class="group" aria-labelledby="access-connections">
      <h2 id="access-connections" class="section">{{ t('admin.access.connections') }}</h2>
      <p class="muted">{{ t(data.connections.length ? 'admin.access.connectionsText' : 'admin.access.noConnections') }}</p>
      <CoarTable v-if="data.connections.length" separated class="connections">
        <thead>
          <tr>
            <th scope="col">{{ t('admin.access.client') }}</th>
            <th v-if="!narrow" scope="col">{{ t('admin.access.caller') }}</th>
            <th v-if="!narrow" scope="col">{{ t('admin.access.since') }}</th>
            <th v-if="!narrow" scope="col">{{ t('admin.callers.last') }}</th>
            <th scope="col"><span class="visually-hidden">{{ t('admin.access.disconnect') }}</span></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="connection in data.connections" :key="connection.id">
            <th scope="row">
              <span class="client">
                <CoarIcon name="bot" size="m" />
                <span :title="connection.client ?? undefined">{{ clientOf(connection) }}<span v-if="narrow" class="muted caller">{{ nameOf(connection) }}, {{ lastOf(connection) }}</span></span>
              </span>
            </th>
            <td v-if="!narrow">{{ nameOf(connection) }}</td>
            <td v-if="!narrow"><time :datetime="connection.createdAt" :title="moment(connection.createdAt)">{{ ago(connection.createdAt) }}</time></td>
            <td v-if="!narrow" :title="connection.lastAt ? moment(connection.lastAt) : undefined">{{ lastOf(connection) }}</td>
            <td class="end">
              <CoarButton
                variant="tertiary" size="s" icon-start="unplug" :loading="ending === connection.id"
                :aria-label="t('admin.access.disconnectWhat', { client: clientOf(connection), name: nameOf(connection) })" @click="disconnect(connection)"
              >
                {{ t('admin.access.disconnect') }}
              </CoarButton>
            </td>
          </tr>
        </tbody>
      </CoarTable>
    </section>

    <section v-if="data.groups.length" class="group" aria-labelledby="access-groups">
      <h2 id="access-groups" class="section">{{ t('admin.access.groups') }}</h2>
      <p class="muted">{{ t('admin.access.groupsText') }}</p>
      <ul class="who">
        <li v-for="group in data.groups" :key="group.name">
          <CoarIcon name="users" size="m" />
          <span>{{ group.name }}<span v-if="!group.hasPermissions" class="muted">{{ ' ' }}{{ t('admin.access.noPermissions') }}</span></span>
        </li>
      </ul>
    </section>
  </template>
</template>

<style scoped>
.who {
  display: flex;
  flex-wrap: wrap;
  gap: 10px 28px;
  margin: 6px 0 0;
  padding: 0;
  list-style: none;
}

.who li {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
  overflow-wrap: anywhere;
}

.client {
  display: flex;
  align-items: center;
  gap: 12px;
  overflow-wrap: anywhere;
}

.caller {
  display: block;
  font-weight: 400;
}

/* The table sets its cells to the start. Its class makes this rule win. */
.connections .end {
  text-align: end;
}
</style>
