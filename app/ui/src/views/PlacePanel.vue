<script setup lang="ts">
import { CoarButton, CoarMenu, CoarMenuItem, CoarNotice, CoarPopover, CoarSpinner, CoarTab, CoarTabGroup, useDialog } from '@cocoar/vue-ui';
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import { api, ApiError } from '../api/client';
import type { EditPlace, EntryInput, FactAlternative, PlaceAnswer, PlaceSummary } from '../api/contracts';
import CategorySymbol from '../components/CategorySymbol.vue';
import ConflictCard from '../components/ConflictCard.vue';
import HoursWeek from '../components/HoursWeek.vue';
import MergeDialog from '../components/MergeDialog.vue';
import NoteDialog from '../components/NoteDialog.vue';
import PlaceFacts from '../components/PlaceFacts.vue';
import PlaceHistory from '../components/PlaceHistory.vue';
import PlaceImage from '../components/PlaceImage.vue';
import PlaceRow from '../components/PlaceRow.vue';
import PlaceSources from '../components/PlaceSources.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import { useCategoryName } from '../components/category-name';
import { useFeatureText } from '../components/feature-text';
import type { PlaceProfile } from '../api/contracts';
import { inLanguage } from '../domain/attributes';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { may } from '../session';
import { arrive } from '../way-back';

const props = defineProps<{ id: string }>();
const emit = defineEmits<{ shown: [place: PlaceProfile]; changed: [] }>();

const route = useRoute();
const { t, language } = useText();
const { describe, done, fail } = useFeedback();
const categoryName = useCategoryName();
const featureText = useFeatureText();
const dialog = useDialog();
const { data: answer, error, loading, reload } = useLoad(() => api.place(props.id));
const busy = ref(false);
const tab = ref('overview');
const editable = computed(() => may('edit') && answer.value?.resolution !== 'withdrawn');
const place = computed(() => answer.value?.place ?? null);
const about = computed(() => inLanguage(place.value?.shortDescription, language.value));
const heading = useTemplateRef('heading');

watch(() => props.id, () => {
  answer.value = null;
  tab.value = 'overview';
  void reload();
}, { immediate: true });
watch(place, (shown) => shown && emit('shown', shown));
watch(() => place.value?.id, async () => {
  await nextTick();
  arrive(heading.value);
});

async function run(change: (place: PlaceProfile) => Promise<PlaceAnswer>, message: string): Promise<void> {
  if (!place.value || busy.value) return;
  busy.value = true;
  try {
    const next = await change(place.value);
    // Undoing a merge answers for the other place.
    if (next.id === props.id) answer.value = next;
    else await reload();
    done(message);
    emit('changed');
  } catch (reason) {
    fail(reason);
    if (reason instanceof ApiError && reason.code === 'revision_changed') await reload();
  } finally {
    busy.value = false;
  }
}

const edit = (change: Omit<EditPlace, 'expectedRevision'>, message = t('place.saved')) =>
  run((p) => api.edit(p.id, { expectedRevision: p.revision, ...change }), message);

/** The same value again: from now on the person knows what the sources say. */
function confirm(attribute: string): void {
  const { value, source } = place.value!.facts[attribute]!;
  const entry: EntryInput = {
    attribute,
    value,
    pinned: source.pinned ?? false,
    validUntil: source.validUntil,
    origin: { url: source.url, note: source.note, observedOn: source.observedOn },
  };
  void edit({ entries: [entry] }, t('conflict.confirmed'));
}
const retract = (attribute: string, message?: string) => edit({ retract: [attribute] }, message);
const fix = (attribute: string, alternative: FactAlternative) =>
  edit({ entries: [{ attribute, value: alternative.value, origin: { note: alternative.source.name } }] });

function ask(title: string, text: string, action: string, danger = false): Promise<string | undefined> {
  return dialog.open<string>(NoteDialog, { title, size: 's' }, { text, action, danger }).result;
}

async function close(): Promise<void> {
  const note = await ask(t('change.close'), t('change.closeText'), t('action.confirm'));
  if (note !== undefined) await edit({ entries: [{ attribute: 'operating_status', value: 'permanently_closed' }], note: note || null });
}
async function withdraw(): Promise<void> {
  const note = await ask(t('change.withdraw'), t('change.withdrawText'), t('change.withdraw'), true);
  if (note !== undefined) await run((p) => api.withdraw(p.id, { expectedRevision: p.revision, note: note || null }), t('place.saved'));
}
async function reinstate(): Promise<void> {
  const note = await ask(t('change.reinstate'), t('change.reinstateText'), t('change.reinstate'));
  if (note !== undefined) await run((p) => api.reinstate(p.id, { expectedRevision: p.revision, note: note || null }), t('place.saved'));
}
async function merge(): Promise<void> {
  const choice = await dialog.open<{ into: PlaceSummary; note: string }>(MergeDialog, { title: t('change.merge'), size: 'm' }, { place: place.value }).result;
  if (choice) await run((p) => api.merge(p.id, { expectedRevision: p.revision, into: choice.into.id, note: choice.note || null }), t('place.saved'));
}
/** A choice does not close the popover around the menu. A new one starts closed. */
const menusUsed = ref(0);
function choose(action: () => Promise<void>): void {
  menusUsed.value++;
  void action();
}

async function unmerge(merged: PlaceSummary): Promise<void> {
  const note = await ask(t('sources.unmerge'), t('sources.unmergeText', { name: merged.name }), t('sources.unmerge'));
  if (note !== undefined) await run((p) => api.unmerge(merged.id, { expectedRevision: p.revision, note: note || null }), t('place.saved'));
}
</script>

<template>
  <div class="place">
    <div class="bar">
      <CoarButton variant="ghost" size="s" icon-start="arrow-left" :to="{ name: 'discover', query: route.query }">{{ t('search.list') }}</CoarButton>
      <div v-if="place && may('edit')" class="row">
        <CoarButton v-if="editable" variant="secondary" size="s" icon-start="pencil" :to="{ name: 'edit', params: { id: place.id }, query: route.query }">{{ t('action.edit') }}</CoarButton>
        <CoarPopover :key="menusUsed" mode="click">
          <CoarButton variant="ghost" size="s" icon-start="ellipsis-vertical" :aria-label="t('action.more')" :disabled="busy" />
          <template #content>
            <CoarMenu borderless>
              <template v-if="editable">
                <CoarMenuItem v-if="place.operatingStatus !== 'permanently_closed'" icon="lock" :label="t('change.close')" @clicked="choose(close)" />
                <CoarMenuItem icon="link" :label="t('change.merge')" @clicked="choose(merge)" />
                <CoarMenuItem icon="eye-off" :label="t('change.withdraw')" @clicked="choose(withdraw)" />
              </template>
              <CoarMenuItem v-else icon="rotate-ccw" :label="t('change.reinstate')" @clicked="choose(reinstate)" />
            </CoarMenu>
          </template>
        </CoarPopover>
      </div>
    </div>

    <StateMessage v-if="error" icon="triangle-alert" :title="t('error.title')" :text="describe(error)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="reload">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <div v-else-if="!answer && loading" class="waiting"><CoarSpinner :label="t('coar.ui.button.loading')" /></div>
    <StateMessage v-else-if="answer?.resolution === 'unknown_id'" icon="circle-help" :title="t('resolution.unknown_id.title')" :text="t('resolution.unknown_id.text')" />
    <template v-else-if="answer?.resolution === 'ambiguous'">
      <StateMessage icon="circle-help" :title="t('resolution.ambiguous.title')" :text="t('resolution.ambiguous.text')" />
      <div class="rows">
        <PlaceRow v-for="candidate in answer.candidates" :key="candidate.id" :place="candidate" :to="{ name: 'place', params: { id: candidate.id }, query: route.query }" />
      </div>
    </template>

    <template v-else-if="place">
      <header>
        <CategorySymbol :category="place.category" />
        <div>
          <h1 ref="heading" tabindex="-1">{{ place.name }}</h1>
          <p v-if="about">{{ about }}</p>
          <p v-for="feature in place.features" :key="feature.key">{{ featureText(feature) }}</p>
          <p class="muted">{{ categoryName(place.category) }}</p>
        </div>
      </header>
      <PlaceImage v-if="place.image" :image="place.image" :name="place.name" />
      <div class="row states">
        <StatusText :tone="place.operatingStatus === 'operational' ? 'success' : 'neutral'">{{ t(`operating.${place.operatingStatus}`) }}</StatusText>
        <StatusText v-if="place.curated">{{ t('place.curated') }}</StatusText>
      </div>
      <CoarNotice v-if="answer?.resolution === 'redirected'" variant="info">{{ t('resolution.redirected') }}</CoarNotice>
      <CoarNotice v-if="answer?.resolution === 'withdrawn'" variant="warning">{{ t('resolution.withdrawn') }}</CoarNotice>
      <CoarNotice v-if="place.positionDoubtful" variant="warning">{{ t('place.doubtfulText') }}</CoarNotice>

      <ConflictCard
        v-for="attribute in place.conflicts"
        :key="attribute"
        :attribute="attribute"
        :fact="place.facts[attribute]!"
        :editable="editable"
        :busy="busy"
        @confirm="confirm(attribute)"
        @adopt="retract(attribute, t('conflict.adopted'))"
      />

      <CoarTabGroup v-if="may('edit')" v-model="tab">
        <CoarTab id="overview">
          {{ t('place.tabs.overview') }}
          <template #content>
            <div class="groups tab"><HoursWeek v-if="place.operatingStatus !== 'permanently_closed'" :place="place" /><PlaceFacts :place="place" :editable="editable" :busy="busy" @fix="fix" /></div>
          </template>
        </CoarTab>
        <CoarTab id="sources">
          {{ t('place.tabs.sources') }}
          <template #content><div class="tab"><PlaceSources :place="place" :busy="busy" @retract="retract" @unmerge="unmerge" /></div></template>
        </CoarTab>
        <CoarTab id="history">
          {{ t('place.tabs.history') }}
          <template #content><div class="tab"><PlaceHistory :place="place" /></div></template>
        </CoarTab>
      </CoarTabGroup>
      <div v-else class="groups">
        <HoursWeek v-if="place.operatingStatus !== 'permanently_closed'" :place="place" />
        <PlaceFacts :place="place" :editable="false" :busy="busy" />
      </div>
    </template>
  </div>
</template>

<style scoped>
.place {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 12px;
  align-content: start;
  padding: 0 16px 24px;
}

.bar {
  position: sticky;
  z-index: 2;
  top: 0;
  display: flex;
  justify-content: space-between;
  margin: 0 -16px;
  padding: 8px;
  background: var(--coar-background-neutral-primary);
}

.waiting {
  display: grid;
  place-items: center;
  min-height: 200px;
}

header {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  align-items: center;
  gap: 12px;
}

h1 {
  overflow-wrap: anywhere;
}

.states {
  gap: 0 16px;
}

.tab {
  padding-top: 12px;
}
</style>
