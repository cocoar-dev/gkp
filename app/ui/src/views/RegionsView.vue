<script setup lang="ts">
import { CoarButton, CoarNotice, CoarSpinner, CoarTextInput, useDialog } from '@cocoar/vue-ui';
import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { api } from '../api/client';
import type { RegionInfo } from '../api/contracts';
import RegionDetail from '../components/RegionDetail.vue';
import RegionMap from '../components/RegionMap.vue';
import SplitLayout from '../components/SplitLayout.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import { regionStatusTone } from '../domain/region-status';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { regionTitle } from '../regions';

const route = useRoute();
const router = useRouter();
const dialog = useDialog();
const { t, language, ago } = useText();
const { describe, done, fail } = useFeedback();
const map = useTemplateRef('map');

// The borders stay as they are, and are large.
const shapes = useLoad(api.regionShapes);
const { data, error, loading, reload } = useLoad(api.regions);
onMounted(() => Promise.all([shapes.reload(), reload()]));

/** An import goes on without this page. Somebody who looks at it sees what becomes of it. */
let timer: ReturnType<typeof setTimeout> | undefined;
watch([data, error], () => {
  clearTimeout(timer);
  const busy = data.value?.regions.some((region) => region.state === 'running' || region.state === 'waiting');
  timer = setTimeout(reload, busy ? 5_000 : 60_000);
});
onBeforeUnmount(() => clearTimeout(timer));

const regions = computed(() =>
  (data.value?.regions ?? [])
    .map((region) => ({ region, title: regionTitle(region, language.value) }))
    .sort((a, b) => a.title.localeCompare(b.title, language.value)),
);
const question = ref('');
const plain = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
const groups = computed(() => {
  const asked = plain(question.value.trim());
  const only = (fits: (region: RegionInfo) => boolean) => regions.value.filter(({ region }) => fits(region));
  if (asked) {
    const found = regions.value.filter(({ region, title }) => [title, region.name ?? '', region.key].some((name) => plain(name).includes(asked)));
    return [{ name: t('regions.found'), none: t('regions.noMatch'), items: found }];
  }
  const once = only((region) => !region.on && region.state !== 'available');
  return [{ name: t('regions.on'), none: t('regions.none'), items: only((region) => region.on) }, ...(once.length ? [{ name: t('regions.once'), none: '', items: once }] : [])];
});

const selected = computed<string | null>({
  get: () => (typeof route.query.region === 'string' ? route.query.region : null),
  set: (key) => void router.replace({ query: key ? { region: key } : {} }),
});
const chosen = computed(() => regions.value.find(({ region }) => region.key === selected.value));
const toolMissing = computed(() => !!data.value && !data.value.tool?.present);

function open(key: string): void {
  selected.value = key;
  map.value?.show(key);
}

const busy = ref(false);
async function run(action: () => Promise<unknown>, said: string): Promise<void> {
  if (busy.value) return;
  busy.value = true;
  try {
    await action();
    done(said);
  } catch (reason) {
    fail(reason);
  } finally {
    busy.value = false;
    await reload();
  }
}

async function turn(on: boolean): Promise<void> {
  if (!chosen.value) return;
  const { region: { key }, title: name } = chosen.value;
  if (!on) {
    const sure = await dialog.confirm({ title: t('regions.turnOffTitle', { name }), message: t('regions.turnOffText'), confirmText: t('regions.turnOff'), cancelText: t('action.cancel') }).result;
    if (!sure) return;
  }
  await run(() => api.chooseRegion(key, on), t(on ? 'regions.turnedOn' : 'regions.turnedOff', { name }));
}

const refresh = () => chosen.value && run(() => api.refreshRegion(chosen.value!.region.key), t('regions.refreshed', { name: chosen.value.title }));
</script>

<template>
  <SplitLayout>
    <div class="side groups">
      <StateMessage v-if="(error && !data) || shapes.error.value" icon="triangle-alert" :title="t('error.title')" :text="describe(error ?? shapes.error.value)">
        <CoarButton variant="secondary" icon-start="refresh-cw" @click="(reload(), shapes.reload())">{{ t('action.reload') }}</CoarButton>
      </StateMessage>
      <CoarSpinner v-else-if="!data && loading" :label="t('coar.ui.button.loading')" />
      <RegionDetail v-else-if="chosen" v-bind="chosen" :busy="busy" @close="selected = null" @turn="turn" @refresh="refresh" />
      <template v-else-if="data">
        <header class="group">
          <h1>{{ t('regions.title') }}</h1>
          <p class="muted">{{ t('regions.text') }}</p>
        </header>
        <CoarNotice v-if="toolMissing" variant="warning" :label="t('regions.toolMissing')">
          {{ t('regions.toolMissingText') }}<template v-if="data.tool">{{ ' ' }}{{ t('regions.toolSeen', { moment: ago(data.tool.seenAt) }) }}</template>
        </CoarNotice>
        <CoarTextInput v-model="question" :placeholder="t('regions.search')" :aria-label="t('regions.search')" clearable />
        <section v-for="group in groups" :key="group.name" class="group">
          <h2 class="section">{{ group.name }}</h2>
          <p v-if="!group.items.length" class="muted">{{ group.none }}</p>
          <ul v-else :aria-label="group.name">
            <li v-for="{ region, title } in group.items" :key="region.key">
              <button type="button" class="region" @click="open(region.key)">
                <span class="place-name">{{ title }}</span>
                <StatusText :tone="regionStatusTone[region.state]">{{ t(`regions.state.${region.state}`) }}</StatusText>
              </button>
            </li>
          </ul>
        </section>
      </template>
    </div>
    <template #map>
      <RegionMap v-if="data && shapes.data.value" ref="map" v-model:selected="selected" :regions="data.regions" :shapes="shapes.data.value" />
    </template>
  </SplitLayout>
</template>

<style scoped>
.side {
  padding: 24px;
}

.region {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: 2px 12px;
  width: 100%;
  padding: 10px 0;
  border: 0;
  border-bottom: 1px solid var(--coar-border-neutral-tertiary);
  background: none;
  color: inherit;
  font: inherit;
  text-align: start;
  cursor: pointer;
}

.region:hover .place-name {
  color: var(--coar-text-accent-primary);
}

.region:focus-visible {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
}
</style>
