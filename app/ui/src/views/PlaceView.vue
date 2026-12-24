<script setup lang="ts">
import { CoarButton, CoarMenu, CoarMenuItem, CoarNotice, CoarPopover, CoarSpinner, CoarTab, CoarTabGroup, CoarTag, useDialog } from '@cocoar/vue-ui';
import { computed, nextTick, ref, shallowRef, useTemplateRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { api, ApiError } from '../api/client';
import type { EditPlace, EntryInput, FactAlternative, HoursAnswer, PlaceAnswer, PlaceProfile, PlaceSummary, ReportInfo } from '../api/contracts';
import ConflictCard from '../components/ConflictCard.vue';
import HoursWeek from '../components/HoursWeek.vue';
import MergeDialog from '../components/MergeDialog.vue';
import NoteDialog from '../components/NoteDialog.vue';
import OpenState from '../components/OpenState.vue';
import PlaceFacts from '../components/PlaceFacts.vue';
import PlaceHistory from '../components/PlaceHistory.vue';
import PlaceImage from '../components/PlaceImage.vue';
import PlaceMap from '../components/PlaceMap.vue';
import PlacePicture from '../components/PlacePicture.vue';
import PlaceRow from '../components/PlaceRow.vue';
import PlaceSources from '../components/PlaceSources.vue';
import ReportBox from '../components/ReportBox.vue';
import ReportCard from '../components/ReportCard.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import { useCategoryName } from '../components/category-name';
import { useFeatureText } from '../components/feature-text';
import { inLanguage, webLink } from '../domain/attributes';
import { longestWord } from '../domain/names';
import { walkMinutes } from '../domain/walk';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import { refreshOpenReports } from '../open-reports';
import { useReportActions } from '../report-actions';
import { forgetResults, toMap } from '../search-session';
import { may } from '../session';
import { arrive } from '../way-back';

const props = defineProps<{ id: string }>();

const route = useRoute();
const router = useRouter();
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

// Around it

/** Metres: what somebody still sees as next door. */
const NEXT_DOOR = 600;
const around = shallowRef<PlaceSummary[]>([]);
const neighbours = computed(() => around.value.filter((p) => p.image && !p.positionDoubtful).slice(0, 5));
const hours = shallowRef<HoursAnswer | null>(null);
const markers = computed(() => (place.value ? [{ ...place.value, open: hours.value?.opening?.status === 'open' }, ...around.value.map(toMap)] : []));
watch(() => place.value?.id, async (id) => {
  around.value = [];
  hours.value = null;
  if (!id) return;
  // Without its surroundings the page still has all of the place.
  const answer = await api.search({ ...place.value!.position, radius: NEXT_DOOR, at: 'now', limit: 30 }).catch(() => null);
  if (place.value?.id === id && answer) around.value = answer.items.filter((p) => p.id !== id);
}, { immediate: true });

// What people reported

const reports = shallowRef<ReportInfo[]>([]);
/** An editor sees what is open, everybody else what became of the own reports. */
async function loadReports(): Promise<void> {
  const id = place.value?.id;
  if (!id || !may('suggest')) return;
  // Without them the page still has all of the place.
  const answer = await api.reports({ place: id, status: may('edit') ? 'open' : undefined, limit: may('edit') ? 50 : 3 }).catch(() => null);
  if (place.value?.id === id && answer) reports.value = answer.items;
}
watch(() => place.value?.id, () => {
  reports.value = [];
  void loadReports();
}, { immediate: true });
const { busy: deciding, close: closeReported, settle, decline } = useReportActions(() => Promise.all([reload(), loadReports()]));
function reported(): void {
  void loadReports();
  if (may('edit')) void refreshOpenReports();
}

/** The app for maps that the device most likely has. */
const directions = computed(() => {
  const { lat, lon } = place.value!.position;
  return /Mac|iPhone|iPad/.test(navigator.userAgent) ? `https://maps.apple.com/?daddr=${lat},${lon}` : `https://www.google.com/maps/dir/?api=1&destination=${lat},${lon}`;
});
const phone = computed(() => place.value?.phone?.replace(/[^+\d]/g, ''));
const town = computed(() => place.value?.address?.locality);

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
    forgetResults();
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
  <div class="page place">
    <div class="bar">
      <CoarButton variant="ghost" size="s" icon-start="arrow-left" :to="{ name: 'discover', query: route.query }">{{ t('place.back') }}</CoarButton>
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
      <div class="rows candidates">
        <PlaceRow v-for="candidate in answer.candidates" :key="candidate.id" :place="candidate" :to="{ name: 'place', params: { id: candidate.id }, query: route.query }" />
      </div>
    </template>

    <article v-else-if="place">
      <header :class="{ pictured: place.image }">
        <PlaceImage v-if="place.image" :image="place.image" :name="place.name" />
        <div class="intro">
          <h1 ref="heading" class="display" :style="{ '--longest': longestWord(place.name) }" tabindex="-1">{{ place.name }}</h1>
          <p class="lead">{{ [categoryName(place.category), town].filter(Boolean).join(', ') }}<template v-if="about"><br />{{ about }}</template></p>
          <p v-for="feature in place.features" :key="feature.key"><CoarTag variant="accent">{{ featureText(feature) }}</CoarTag></p>
          <p class="row states">
            <OpenState :opening="hours?.opening" :operating-status="place.operatingStatus" />
            <StatusText v-if="place.curated">{{ t('place.curated') }}</StatusText>
          </p>
          <div class="row">
            <CoarButton icon-start="navigation" :href="directions" target="_blank">{{ t('place.directions') }}</CoarButton>
            <CoarButton v-if="phone" variant="secondary" icon-start="phone" :href="`tel:${phone}`">{{ t('place.call') }}</CoarButton>
            <CoarButton v-if="webLink(place.website)" variant="secondary" icon-start="globe" :href="webLink(place.website)!" target="_blank">{{ t('attribute.website') }}</CoarButton>
          </div>
        </div>
      </header>

      <div class="notices">
        <CoarNotice v-if="answer?.resolution === 'redirected'" variant="info">{{ t('resolution.redirected') }}</CoarNotice>
        <CoarNotice v-if="answer?.resolution === 'withdrawn'" variant="warning">{{ t('resolution.withdrawn') }}</CoarNotice>
        <CoarNotice v-if="place.positionDoubtful" variant="warning">{{ t('place.doubtfulText') }}</CoarNotice>
        <template v-if="may('edit')">
          <ReportCard v-for="report in reports" :key="report.id" class="reported" :report="report" actions :busy="deciding" @close="closeReported(report)" @settle="settle(report)" @decline="decline(report)" />
        </template>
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
      </div>

      <div class="body">
        <CoarTabGroup v-if="may('edit')" v-model="tab">
          <CoarTab id="overview">
            {{ t('place.tabs.overview') }}
            <template #content>
              <div class="sheets tab">
                <HoursWeek v-if="place.operatingStatus !== 'permanently_closed'" class="sheet" :place="place" @read="hours = $event" />
                <PlaceFacts class="sheet" :place="place" :editable="editable" :busy="busy" @fix="fix" />
                <ReportBox class="sheet" :place-id="place.id" @sent="reported" />
              </div>
            </template>
          </CoarTab>
          <CoarTab id="sources">
            {{ t('place.tabs.sources') }}
            <template #content><div class="tab sheet"><PlaceSources :place="place" :busy="busy" @retract="retract" @unmerge="unmerge" /></div></template>
          </CoarTab>
          <CoarTab id="history">
            {{ t('place.tabs.history') }}
            <template #content><div class="tab sheet"><PlaceHistory :place="place" /></div></template>
          </CoarTab>
        </CoarTabGroup>
        <div v-else class="sheets">
          <HoursWeek v-if="place.operatingStatus !== 'permanently_closed'" class="sheet" :place="place" @read="hours = $event" />
          <PlaceFacts class="sheet" :place="place" :editable="false" :busy="busy" />
          <div v-if="may('suggest')" class="sheet reporting">
            <ReportBox :place-id="place.id" @sent="reported" />
            <ReportCard v-for="report in reports" :key="report.id" class="own" :report="report" />
          </div>
        </div>

        <aside>
          <div class="map"><PlaceMap :key="place.id" :places="markers" :selected="place.id" :around="place.position" embedded @select="(id) => id !== place!.id && router.push({ name: 'place', params: { id }, query: route.query })" /></div>
          <section v-if="neighbours.length">
            <h2 class="section">{{ t('place.nearby') }}</h2>
            <ul>
              <li v-for="next in neighbours" :key="next.id">
                <RouterLink class="next" :to="{ name: 'place', params: { id: next.id }, query: route.query }">
                  <PlacePicture class="shot" :image="next.image" :category="next.category" />
                  <span class="words"><span class="place-name">{{ next.name }}</span><span class="quiet">{{ categoryName(next.category) }}</span></span>
                  <span class="quiet num">{{ t('walk.short', { count: walkMinutes(next.metres!) }) }}</span>
                </RouterLink>
              </li>
            </ul>
          </section>
        </aside>
      </div>
    </article>
  </div>
</template>

<style scoped>
.place {
  padding-top: 0;
}

.bar {
  position: sticky;
  z-index: 3;
  top: 0;
  display: flex;
  justify-content: space-between;
  margin: 0 -12px;
  padding: 10px 0;
  background: var(--canvas);
}

.waiting {
  display: grid;
  place-items: center;
  min-height: 200px;
}

.candidates {
  max-width: 560px;
  margin: 0 auto;

  --row-surface: var(--coar-background-neutral-primary);
}

header.pictured {
  display: grid;
  grid-template-columns: minmax(0, 1.15fr) minmax(0, 1fr);
  align-items: center;
  gap: 48px;
}

/* Without its picture there is nothing to share the width with. */
header.pictured:not(:has(figure)) {
  grid-template-columns: minmax(0, 1fr);
}

.intro {
  container-type: inline-size;
  display: grid;
  justify-items: start;
  gap: 14px;
}

.lead {
  font-size: 19px;
  line-height: 1.45;
}

.states {
  gap: 4px 18px;
}

.notices {
  display: grid;
  gap: 12px;
  margin-top: 24px;
}

.notices:empty {
  display: none;
}

.body {
  display: grid;
  grid-template-columns: minmax(0, 1.55fr) minmax(280px, 1fr);
  align-items: start;
  gap: 32px;
  margin-top: 32px;
}

.sheets {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--coar-spacing-m);
}

.sheet {
  padding: 24px 28px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
}

.reported {
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
}

.reporting {
  display: grid;
  gap: 16px;
}

.own {
  padding: 16px 0 0;
  border-top: 1px solid var(--coar-border-neutral-tertiary);
}

.tab {
  margin-top: var(--coar-spacing-m);
}

.map {
  height: 320px;
  overflow: hidden;
  border-radius: var(--coar-card-radius);
}

aside > section {
  margin-top: 28px;
}

aside ul {
  margin-top: 8px;
}

.next {
  display: grid;
  grid-template-columns: 56px minmax(0, 1fr) auto;
  align-items: center;
  gap: 14px;
  padding: 8px;
  border-radius: var(--coar-card-radius);
  color: inherit;
  text-decoration: none;
}

.next:hover {
  background: var(--coar-background-neutral-tertiary);
}

.next:focus-visible {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
}

.shot {
  width: 56px;
  height: 48px;
  border-radius: var(--coar-card-radius);
}

.words {
  display: grid;
}

.words .place-name {
  font-size: 17px;
}

.quiet {
  color: var(--coar-text-neutral-secondary);
}

@media (max-width: 900px) {
  header.pictured,
  .body {
    grid-template-columns: minmax(0, 1fr);
    gap: 24px;
  }
}

@media (max-width: 700px) {
  .sheet {
    padding: 18px 16px;
  }
}
</style>
