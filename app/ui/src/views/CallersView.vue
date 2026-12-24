<script setup lang="ts">
import { CoarAvatar, CoarButton, CoarIcon, CoarLink, CoarSpinner, CoarTable } from '@cocoar/vue-ui';
import { computed, onMounted } from 'vue';
import { api } from '../api/client';
import type { CallerInfo, CallerUse, Permission } from '../api/contracts';
import AccessSections from '../components/AccessSections.vue';
import DayBars from '../components/DayBars.vue';
import StateMessage from '../components/StateMessage.vue';
import { clientName, initials } from '../domain/names';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { narrow } from '../preferences';
import { session } from '../session';

const { t, number, ago, moment } = useText();
const { describe } = useFeedback();
const { data, error, loading, reload } = useLoad(api.callers);
onMounted(reload);

const permissions: Permission[] = ['read', 'suggest', 'edit', 'publish', 'admin'];
const kinds = computed(() =>
  (['person', 'service'] as const).map((kind) => ({ kind, callers: data.value?.filter((caller) => caller.kind === kind) ?? [] })).filter(({ callers }) => callers.length),
);
/** A service has no name of its own, only the one it signs in with. */
const nameOf = (caller: CallerInfo) => caller.name ?? caller.uses[0]?.client ?? caller.id;
function wayOf(caller: CallerInfo, use: CallerUse): string {
  const way = t(`admin.callers.way.${use.way}`);
  return use.client && use.client !== nameOf(caller) ? t('admin.callers.with', { way, client: clientName(use.client) }) : way;
}
const permissionsOf = (caller: CallerInfo) => permissions.filter((p) => caller.permissions.includes(p)).map((p) => t(`admin.permission.${p}`)).join(', ');
const requests = (caller: CallerInfo) => caller.uses.reduce((sum, use) => sum + use.requests, 0);
</script>

<template>
  <div class="page groups">
    <div class="head">
      <div class="group">
        <h1>{{ t('admin.page.callers') }}</h1>
        <p class="muted">{{ t('admin.callers.text') }}</p>
      </div>
      <!-- The provider of the sign-in grants the rights. Here they are only shown. -->
      <CoarLink v-if="session.me?.peopleAddress" :href="session.me.peopleAddress" target="_blank" class="manage">{{ t('admin.callers.manage') }}<CoarIcon name="external-link" size="s" /></CoarLink>
    </div>
    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
    <StateMessage v-else-if="!kinds.length" icon="users" :title="t('admin.callers.none')" :text="t('admin.callers.noneText')" />
    <template v-else>
      <section v-for="{ kind, callers } in kinds" :key="kind" class="group" :aria-labelledby="`callers-${kind}`">
        <h2 :id="`callers-${kind}`" class="section">{{ t(`admin.callers.kind.${kind}`) }}</h2>
        <div class="scroll">
          <CoarTable separated class="callers" :class="{ narrow }">
            <thead>
              <tr>
                <th scope="col">{{ t('admin.callers.name') }}</th>
                <template v-if="!narrow">
                  <th v-for="permission in permissions" :key="permission" scope="col" class="may">{{ t(`admin.permission.${permission}`) }}</th>
                  <th scope="col" class="days">{{ t('admin.callers.days') }}</th>
                </template>
                <th scope="col" class="count">{{ t('admin.callers.count') }}</th>
                <th scope="col" class="last">{{ t('admin.callers.last') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="caller in callers" :key="caller.id">
                <th scope="row">
                  <span class="who">
                    <CoarAvatar v-if="kind === 'person'" shape="square" :name="nameOf(caller)" :initials="initials(nameOf(caller))" size="s" />
                    <CoarIcon v-else name="server" size="m" />
                    <span>
                      {{ nameOf(caller) }}
                      <span v-for="use in caller.uses" :key="`${use.way}/${use.client}`" class="muted way">{{ wayOf(caller, use) }}</span>
                      <span v-if="narrow" class="muted way">{{ permissionsOf(caller) }}</span>
                    </span>
                  </span>
                </th>
                <template v-if="!narrow">
                  <td v-for="permission in permissions" :key="permission" class="may">
                    <CoarIcon v-if="caller.permissions.includes(permission)" name="check" size="m" class="yes" />
                    <span v-else aria-hidden="true" class="muted">–</span>
                    <span class="visually-hidden">{{ t(caller.permissions.includes(permission) ? 'admin.callers.yes' : 'admin.callers.no') }}</span>
                  </td>
                  <td><DayBars :days="caller.days" /></td>
                </template>
                <td class="count num">{{ number(requests(caller)) }}</td>
                <td><time :datetime="caller.lastAt" :title="moment(caller.lastAt)">{{ ago(caller.lastAt) }}</time></td>
              </tr>
            </tbody>
          </CoarTable>
        </div>
      </section>
    </template>
    <AccessSections v-if="data && session.me?.hasDirectory" :callers="data" />
  </div>
</template>

<style scoped>
.head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px 24px;
}

.manage {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.scroll {
  overflow-x: auto;
}

/* The columns of both tables stand below each other. */
.callers {
  table-layout: fixed;
}

.callers:not(.narrow) {
  min-width: 62rem;
}

.narrow :is(th, td) {
  padding-inline: 10px;
}

.may {
  width: 5.5rem;
}

.days {
  width: 11.5rem;
}

.count {
  width: 6.5rem;
}

.last {
  width: 10rem;
}

/* The table sets its cells to the start. Its class makes these rules win. */
.callers .may {
  text-align: center;
}

.callers .count {
  text-align: end;
}

.who {
  display: flex;
  align-items: center;
  gap: 12px;
}

.who > :last-child {
  min-width: 0;
  overflow-wrap: anywhere;
}

.narrow .last {
  width: 6.5rem;
}

.way {
  display: block;
  font-weight: 400;
}

.yes {
  color: var(--coar-text-semantic-success-bold);
}
</style>
