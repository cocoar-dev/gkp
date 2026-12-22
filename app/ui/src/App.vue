<script setup lang="ts">
import { CoarBadge, CoarButton, CoarIcon, CoarNavbar, CoarOverlayHost, CoarPopover, CoarSpinner } from '@cocoar/vue-ui';
import { computed, watch, watchEffect } from 'vue';
import { useRoute } from 'vue-router';
import SettingsPanel from './components/SettingsPanel.vue';
import StateMessage from './components/StateMessage.vue';
import { useFeedback } from './feedback';
import { type TextKey, useText } from './i18n';
import { openReviews, refreshOpenReviews } from './open-reviews';
import { loadSession, may, session, signIn } from './session';

const route = useRoute();
const { t } = useText();
const { describe } = useFeedback();

const pages = computed(() =>
  (
    [
      { name: 'discover', text: 'nav.discover', icon: 'search', shown: may('read') },
      { name: 'reviews', text: 'nav.reviews', icon: 'list-checks', shown: may('edit'), count: openReviews.value },
      { name: 'imports', text: 'nav.imports', icon: 'database', shown: may('publish') },
      { name: 'quality', text: 'nav.quality', icon: 'shield', shown: may('edit') },
    ] satisfies { name: string; text: TextKey; icon: string; shown: boolean; count?: number }[]
  ).filter((page) => page.shown),
);
const current = computed(() => (route.name === 'place' ? 'discover' : route.name));
const allowed = computed(() => may(route.meta.needs ?? 'read'));

watchEffect(() => {
  const page = pages.value.find((p) => p.name === current.value);
  document.title = page ? `${t(page.text)} · ${t('app.name')}` : t('app.name');
});
watch(() => session.state, (state) => state === 'ready' && may('edit') && refreshOpenReviews());
</script>

<template>
  <a class="visually-hidden" href="#content">{{ t('app.skip') }}</a>
  <div v-if="session.state === 'loading'" class="middle"><CoarSpinner size="l" :label="t('coar.ui.button.loading')" /></div>
  <main v-else-if="session.state !== 'ready'" class="middle">
    <StateMessage v-if="session.state === 'signed_out'" icon="lock" :title="t('signIn.title')" :text="t('signIn.text')">
      <CoarButton icon-start="log-in" @click="signIn">{{ t('signIn.action') }}</CoarButton>
    </StateMessage>
    <StateMessage v-else icon="triangle-alert" :title="t('error.title')" :text="describe(session.error)">
      <CoarButton icon-start="refresh-cw" @click="loadSession">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
  </main>
  <div v-else class="shell">
    <CoarNavbar class="top" :elevated="false" bordered>
      <template #start>
        <RouterLink class="brand" :to="{ name: 'discover' }">
          <img src="/favicon.svg" alt="" width="24" height="24" />
          <span>{{ t('app.name') }}</span>
        </RouterLink>
      </template>
      <template #end>
        <CoarButton v-if="may('edit')" class="add" size="s" icon-start="plus" :to="{ name: 'create' }">{{ t('action.add') }}</CoarButton>
        <CoarPopover mode="click">
          <CoarButton variant="ghost" size="s" icon-start="user" :aria-label="t('settings.title')" />
          <template #content><SettingsPanel /></template>
        </CoarPopover>
      </template>
    </CoarNavbar>
    <nav v-if="pages.length > 1" class="pages" :aria-label="t('app.navigation')">
      <RouterLink v-for="page in pages" :key="page.name" :to="{ name: page.name }" :aria-current="current === page.name ? 'page' : undefined">
        <CoarIcon :name="page.icon" size="s" />
        <span>{{ t(page.text) }}</span>
        <CoarBadge v-if="page.count" :content="page.count" :max="99" size="s" variant="warning" />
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
  gap: 10px;
  color: inherit;
  font-weight: 600;
  text-decoration: none;
  white-space: nowrap;
}

/* In the middle of the bar on wide screens, at the bottom within reach of the thumb on phones. */
.pages {
  grid-area: 1 / 1;
  place-self: center;
  display: flex;
  gap: 4px;
  z-index: 1;
}

.pages a {
  position: relative;
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 36px;
  padding: 0 12px;
  border-radius: var(--coar-control-radius);
  color: var(--coar-text-neutral-secondary);
  font-size: 13px;
  font-weight: 500;
  text-decoration: none;
}

.pages a:hover {
  background: var(--coar-background-neutral-tertiary);
}

.pages a[aria-current] {
  background: var(--coar-background-accent-tertiary);
  color: var(--coar-text-accent-primary);
}

/* The page also stands out without the colour. */
.pages a[aria-current]::after {
  position: absolute;
  inset: auto 12px 2px;
  height: 2px;
  border-radius: 1px;
  background: currentColor;
  content: '';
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

@media (max-width: 960px) {
  .brand span {
    display: none;
  }

  .pages {
    place-self: center start;
    gap: 0;
    margin-left: 52px;
  }

  .pages a {
    padding: 0 8px;
  }
}

@media (max-width: 760px) {
  .shell {
    grid-template-rows: auto minmax(0, 1fr) auto;
  }

  .brand span {
    display: inline;
  }

  .pages {
    grid-area: 3 / 1;
    place-self: stretch;
    margin: 0;
    justify-content: space-around;
    padding: 4px 4px calc(4px + env(safe-area-inset-bottom));
    background: var(--coar-background-neutral-primary);
    border-top: 1px solid var(--coar-border-neutral-tertiary);
  }

  .pages a {
    flex: 1;
    flex-direction: column;
    justify-content: center;
    gap: 2px;
    min-height: 48px;
    padding: 0 2px;
    font-size: 11px;
  }

  .pages a > :nth-child(3) {
    position: absolute;
    top: 0;
    left: calc(50% + 8px);
  }
}
</style>
