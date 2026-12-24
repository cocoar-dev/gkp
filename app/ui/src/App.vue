<script setup lang="ts">
import { CoarAvatar, CoarBadge, CoarButton, CoarIcon, CoarNavbar, CoarOverlayHost, CoarPopover, CoarSpinner, useOverlay } from '@cocoar/vue-ui';
import { computed, watch, watchEffect } from 'vue';
import { useRoute } from 'vue-router';
import { adminPages, allowedAdminPages } from './admin-pages';
import FlareMark from './components/FlareMark.vue';
import SettingsPanel from './components/SettingsPanel.vue';
import StateMessage from './components/StateMessage.vue';
import { initials } from './domain/names';
import { useFeedback } from './feedback';
import { type TextKey, useText } from './i18n';
import { openReports, refreshOpenReports } from './open-reports';
import { loadSession, may, session, signIn } from './session';
import SignInView from './views/SignInView.vue';

const route = useRoute();
const { t } = useText();
const { describe } = useFeedback();
const overlays = useOverlay();

const mayAdminister = computed(() => allowedAdminPages().length > 0);
const pages = computed(() =>
  (
    [
      { name: 'home', text: 'nav.home', icon: 'compass', shown: may('read') },
      { name: 'reports', text: 'nav.care', icon: 'list-checks', shown: may('edit'), count: openReports.value },
      { name: 'reports', text: 'nav.reports', icon: 'flag', shown: may('suggest') && !may('edit') },
      { name: 'connect', text: 'nav.connect', icon: 'plug', shown: may('read') },
      { name: 'admin', text: 'nav.admin', icon: 'settings', shown: mayAdminister.value },
    ] satisfies { name: string; text: TextKey; icon: string; shown: boolean; count?: number }[]
  ).filter((page) => page.shown),
);
/** The page of the navigation that another one belongs to. */
const administration = adminPages.flatMap((group) => group.pages);
const parts: Record<string, string> = { place: 'home', discover: 'home', reviews: 'reports', ...Object.fromEntries(administration.map((page) => [page.name, 'admin'])) };
const current = computed(() => parts[String(route.name)] ?? route.name);
const allowed = computed(() => (route.name === 'admin' ? mayAdminister.value : may(route.meta.needs ?? 'read')));

watchEffect(() => {
  if (session.state === 'signed_out') return void (document.title = `${t('signIn.action')} · ${t('app.name')}`);
  const page = administration.find((p) => p.name === route.name) ?? pages.value.find((p) => p.name === current.value);
  document.title = page ? `${t(page.text)} · ${t('app.name')}` : t('app.name');
});
watch(() => session.state, (state) => {
  if (state === 'ready' && may('edit')) void refreshOpenReports();
  // An open dialog would lie over the sign-in page and keep the keyboard to itself.
  if (state === 'signed_out') overlays.closeAll();
});
</script>

<template>
  <a class="visually-hidden" href="#content">{{ t('app.skip') }}</a>
  <div v-if="session.state === 'loading'" class="middle"><CoarSpinner size="l" :label="t('coar.ui.button.loading')" /></div>
  <SignInView v-else-if="session.state === 'signed_out' && session.ownPage" />
  <main v-else-if="session.state !== 'ready'" class="middle">
    <StateMessage v-if="session.state === 'signed_out'" icon="lock" :title="t('signIn.title')" :text="t('signIn.needed')">
      <CoarButton icon-start="log-in" @click="signIn">{{ t('signIn.action') }}</CoarButton>
    </StateMessage>
    <StateMessage v-else icon="triangle-alert" :title="t('error.title')" :text="describe(session.error)">
      <CoarButton icon-start="refresh-cw" @click="loadSession">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
  </main>
  <!-- Stays as it is while somebody whose session ended signs in again. -->
  <div v-if="session.me" v-show="session.state === 'ready'" class="shell">
    <CoarNavbar class="top" :elevated="false" bordered>
      <template #start>
        <RouterLink class="brand" :to="{ name: 'home' }"><FlareMark /><span>{{ t('app.name') }}</span></RouterLink>
      </template>
      <template #end>
        <CoarButton v-if="may('edit')" class="add" variant="secondary" size="s" icon-start="plus" :to="{ name: 'create' }" :aria-label="t('action.add')">{{ t('action.add') }}</CoarButton>
        <CoarPopover mode="click">
          <CoarAvatar shape="square" :name="session.me?.name" :initials="initials(session.me?.name ?? '')" size="s" clickable :aria-label="t('settings.title')" />
          <template #content><SettingsPanel /></template>
        </CoarPopover>
      </template>
    </CoarNavbar>
    <nav class="pages" :aria-label="t('app.navigation')">
      <RouterLink v-for="page in pages" :key="page.name" :to="{ name: page.name }" :aria-current="current === page.name ? 'page' : undefined">
        <CoarIcon class="icon" :name="page.icon" size="m" />
        <span>{{ t(page.text) }}</span>
        <CoarBadge v-if="page.count" :content="page.count" :max="99" size="s" variant="primary" />
      </RouterLink>
    </nav>
    <main id="content" tabindex="-1">
      <RouterView v-if="allowed" />
      <div v-else class="middle">
        <StateMessage icon="lock" :title="t('forbidden.title')" :text="t(may('read') ? 'forbidden.text' : 'forbidden.noRead')" />
      </div>
    </main>
  </div>
  <CoarOverlayHost />
</template>

<style scoped>
.shell {
  display: grid;
  grid-template: auto minmax(0, 1fr) / minmax(0, 1fr);
  height: 100dvh;
}

.top {
  grid-area: 1 / 1;
}

.brand {
  display: flex;
  align-items: center;
  gap: 8px;
  color: inherit;
  font: 620 19px/1 var(--coar-font-family-title);
  letter-spacing: -0.01em;
  text-decoration: none;
  white-space: nowrap;
}

/* In the middle of the bar on wide screens, at the bottom within reach of the thumb on phones. */
.pages {
  z-index: 1;
  grid-area: 1 / 1;
  place-self: center;
  display: flex;
  gap: 4px;
}

.pages a {
  position: relative;
  display: flex;
  align-items: center;
  gap: 6px;
  min-height: 36px;
  padding: 0 12px;
  border-radius: var(--coar-button-radius);
  color: var(--coar-text-neutral-secondary);
  font-size: 15px;
  font-weight: 500;
  text-decoration: none;
  transition: background var(--coar-duration-fast) var(--coar-ease-out);
}

.pages a:hover {
  background: var(--coar-background-neutral-tertiary);
}

.pages a[aria-current] {
  background: var(--coar-background-neutral-tertiary);
  color: var(--coar-text-neutral-primary);
  font-weight: 650;
}

.icon {
  display: none;
}

main {
  min-height: 0;
  outline: none;
}

.middle {
  display: grid;
  place-items: center;
  height: 100%;
}

@media (max-width: 1080px) {
  .brand span {
    display: none;
  }

  .pages {
    place-self: center start;
    gap: 0;
    margin-left: 60px;
  }

  .pages a {
    padding: 0 10px;
  }
}

@media (max-width: 760px) {
  .shell {
    grid-template-rows: auto minmax(0, 1fr) auto;
  }

  .brand span {
    display: inline;
  }

  /* Only its sign, because the space for the thumb is as high as the bar. */
  .add {
    --coar-background-neutral-secondary: transparent;
    aspect-ratio: 1;
    padding: 0;
  }

  .add :deep(.coar-button__content) {
    display: none;
  }

  .pages {
    grid-area: 3 / 1;
    place-self: stretch;
    justify-content: space-around;
    margin: 0;
    padding: 4px 4px calc(4px + env(safe-area-inset-bottom));
    border-top: 1px solid var(--coar-border-neutral-tertiary);
    background: var(--coar-background-neutral-primary);
  }

  .pages a {
    flex: 1;
    flex-direction: column;
    justify-content: center;
    gap: 2px;
    min-width: 0;
    min-height: 50px;
    padding: 0 2px;
    font-size: 11px;
  }

  .pages a[aria-current] {
    background: none;
    color: var(--coar-text-accent-primary);
  }

  .icon {
    display: block;
  }

  .pages a > :nth-child(3) {
    position: absolute;
    top: 0;
    left: calc(50% + 8px);
  }
}
</style>
