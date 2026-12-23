<script setup lang="ts">
import { CoarSidebar, CoarSidebarHeading, CoarSidebarItem } from '@cocoar/vue-ui';
import { computed, nextTick, onMounted, useTemplateRef, watch, watchEffect } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { allowedAdminPages } from '../admin-pages';
import { useText } from '../i18n';
import { narrow } from '../preferences';

/** The frame of the administration. Without a page it opens the first one that the user may see. */
const route = useRoute();
const router = useRouter();
const { t } = useText();
const groups = computed(allowedAdminPages);
watchEffect(() => {
  const first = groups.value[0]?.pages[0];
  if (route.name === 'admin' && first) void router.replace({ name: first.name });
});

// On a phone the pages stand in a row that is wider than the screen.
const frame = useTemplateRef('frame');
async function showCurrent(): Promise<void> {
  await nextTick();
  frame.value?.querySelector('.nav [aria-current="page"]')?.scrollIntoView({ block: 'nearest', inline: 'center' });
}
onMounted(showCurrent);
watch(() => route.name, showCurrent);
</script>

<template>
  <div ref="frame" class="admin">
    <CoarSidebar class="nav" variant="secondary" :side="narrow ? 'top' : 'left'" :aria-label="t('nav.admin')">
      <template v-for="group in groups" :key="group.text">
        <CoarSidebarHeading v-if="!narrow" :label="t(group.text)" />
        <CoarSidebarItem v-for="page in group.pages" :key="page.name" :icon="page.icon" :label="t(page.text)" :to="{ name: page.name }" />
      </template>
    </CoarSidebar>
    <RouterView />
  </div>
</template>

<style scoped>
.admin {
  display: grid;
  grid-template: minmax(0, 1fr) / auto minmax(0, 1fr);
  height: 100%;
}

.nav {
  --coar-sidebar-width: 232px;
}

@media (max-width: 760px) {
  .admin {
    grid-template: auto minmax(0, 1fr) / minmax(0, 1fr);
  }
}
</style>
