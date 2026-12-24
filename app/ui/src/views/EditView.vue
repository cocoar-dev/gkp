<script setup lang="ts">
import { CoarButton, CoarCheckbox, CoarFormField, CoarNotice, CoarNumberInput, CoarSelect, CoarSpinner, CoarTextInput, useDialog } from '@cocoar/vue-ui';
import { Temporal } from '@js-temporal/polyfill';
import { computed, nextTick, onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';
import { ApiError, api } from '../api/client';
import type { OperatingStatus, PlaceProfile, Position, ReportInfo, SimilarPlace, SimilarQuestion } from '../api/contracts';
import PlaceMap from '../components/PlaceMap.vue';
import DateField from '../components/DateField.vue';
import ReportCard from '../components/ReportCard.vue';
import ScheduleEditor from '../components/ScheduleEditor.vue';
import SimilarPlaces from '../components/SimilarPlaces.vue';
import SplitLayout from '../components/SplitLayout.vue';
import StateMessage from '../components/StateMessage.vue';
import StatusText from '../components/StatusText.vue';
import type { Attribute } from '../domain/attributes';
import { type EntryOptions, changedAttributes, findProblems, rebase, toChange, toForm, valueOf } from '../domain/place-form';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { refreshOpenReports } from '../open-reports';
import { forgetResults } from '../search-session';
import { session } from '../session';
import { arrive } from '../way-back';

/** Without an identifier the form adds a place. */
const props = defineProps<{ id?: string }>();

const route = useRoute();
const router = useRouter();
const dialog = useDialog();
const { t, language, date } = useText();
const { describe, done, fail } = useFeedback();
const map = useTemplateRef('map');
const panel = useTemplateRef('panel');
const heading = useTemplateRef('heading');

const place = ref<PlaceProfile | null>(null);
const loadError = ref<unknown>(null);
const base = ref(toForm());
const form = ref(toForm());
const options = ref<EntryOptions>({ url: '', note: '', observedOn: null, pinned: false, validUntil: null });
const submitted = ref(false);
const saving = ref(false);
const rebased = ref(false);
/** Why the platform refused the last attempt. */
const refusal = ref<unknown>(null);

/** What somebody reported, when the editor comes from there. Saving settles it. */
const report = ref<ReportInfo | null>(null);
async function loadReport(): Promise<void> {
  const asked = Number(route.query.report);
  report.value = asked ? ((await api.reports({ place: props.id, status: 'open', limit: 200 })).items.find((r) => r.id === asked) ?? null) : null;
}

const changed = computed(() => changedAttributes(form.value, base.value));
const problems = computed(() => findProblems(form.value, base.value, place.value));
const ready = computed(() => !props.id || place.value !== null);
let leaving = false;

function problem(attribute: Attribute): string | undefined {
  const found = problems.value[attribute];
  // A form nobody filled in yet has no mistakes.
  if (!found || (found === 'required' && !submitted.value)) return undefined;
  if (found !== 'invalid') return t(`form.problem.${found}`);
  if (attribute === 'website' || attribute === 'image') return t(`form.problem.${attribute}`);
  return t(attribute === 'address' ? 'form.problem.country' : 'form.problem.opening_hours');
}

const categories = computed(() =>
  session.reference.categories.map((c) => ({
    value: c.key,
    label: c[language.value],
    group: session.reference.groups.find((g) => g.key === c.group)?.[language.value],
  })),
);
function toggleFeature(key: string): void {
  const chosen = form.value.features;
  form.value.features = chosen.some((f) => f.key === key) ? chosen.filter((f) => f.key !== key) : [...chosen, { key, de: '', en: '' }];
}
const statuses = computed(() =>
  (['unknown', 'operational', 'temporarily_closed', 'permanently_closed'] satisfies OperatingStatus[]).map((value) => ({ value, label: t(`operating.${value}`) })),
);

const position = computed<Position | null>({
  get: () => valueOf(form.value, 'position') as Position | null,
  set: (value) => value && (form.value.position = { ...value }),
});

async function load(): Promise<PlaceProfile | null> {
  const answer = await api.place(props.id!);
  if (!answer.place) throw new ApiError(404, 'not_found', null);
  return answer.place;
}

async function start(): Promise<void> {
  if (!props.id) return arrive(heading.value);
  loadError.value = null;
  try {
    [place.value] = await Promise.all([load(), loadReport()]);
    if (report.value) options.value.note = t('reports.origin', { date: date(report.value.reportedAt) });
    base.value = toForm(place.value);
    form.value = toForm(place.value);
    await nextTick();
    arrive(heading.value);
    map.value?.go(base.value.position as Position, 16.5);
  } catch (error) {
    loadError.value = error;
  }
}
onMounted(start);

// Similar places

const similar = ref<SimilarPlace[]>([]);
const accepted = ref(false);
let typing: ReturnType<typeof setTimeout> | undefined;
let question = '';
let answer = Promise.resolve();

/** Whoever asks the same again waits for the same answer. After a failure the question is asked anew. */
function findSimilar(): Promise<void> {
  const at = position.value;
  const name = form.value.name.trim();
  if (props.id || !at || !name) {
    question = '';
    similar.value = [];
    return Promise.resolve();
  }
  const description = {
    name,
    position: at,
    category: form.value.category,
    address: valueOf(form.value, 'address') as object | null,
    website: valueOf(form.value, 'website') as string | null,
    phone: valueOf(form.value, 'phone') as string | null,
  };
  const asked = JSON.stringify(description);
  if (asked !== question) {
    question = asked;
    answer = ask(description, asked);
  }
  return answer;
}

async function ask(description: SimilarQuestion, asked: string): Promise<void> {
  try {
    const found = await api.similar(description);
    if (asked !== question) return;
    const known = similar.value.map((s) => s.place.id);
    if (found.some((s) => !known.includes(s.place.id))) accepted.value = false;
    similar.value = found;
  } catch (error) {
    if (asked === question) question = '';
    throw error;
  }
}
watch([() => form.value.name, position, () => form.value.category], () => {
  clearTimeout(typing);
  // Only a hint while typing. Saving asks again and reports a failure.
  typing = setTimeout(() => findSimilar().catch(() => {}), 500);
});
const similarMarkers = computed(() => similar.value.map((s, i) => ({ ...s.place, label: String(i + 1) })));

// Saving

function validUntil(): string | null {
  if (!options.value.validUntil) return null;
  // Through the end of the day at the place.
  const zone = place.value?.timeZone ?? Temporal.Now.timeZoneId();
  return Temporal.PlainDate.from(options.value.validUntil).add({ days: 1 }).toZonedDateTime(zone).toInstant().toString();
}

async function showProblem(): Promise<void> {
  await nextTick();
  const first = panel.value?.querySelector<HTMLElement>('[aria-invalid="true"], .similar');
  first?.scrollIntoView({ block: 'center' });
  first?.focus({ preventScroll: true });
}

async function save(): Promise<void> {
  submitted.value = true;
  refusal.value = null;
  if (saving.value || !changed.value.length) return;
  if (Object.keys(problems.value).length) return showProblem();
  saving.value = true;
  try {
    const change = toChange(form.value, base.value, { ...options.value, validUntil: validUntil() });
    let id = props.id;
    if (id) {
      await api.edit(id, { expectedRevision: place.value!.revision, ...change, report: report.value?.id });
    } else {
      await findSimilar();
      if (similar.value.length && !accepted.value) return await showProblem();
      id = (await api.create({ entries: change.entries })).id;
    }
    forgetResults();
    done(t(report.value ? 'reports.adopted' : 'place.saved'));
    if (report.value) void refreshOpenReports();
    leaving = true;
    await router.push({ name: 'place', params: { id }, query: search.value });
  } catch (error) {
    if (error instanceof ApiError && error.code === 'revision_changed') await takeOver();
    else if (error instanceof ApiError && (error.code === 'invalid' || error.code === 'conflict')) {
      refusal.value = error;
      // Somebody else may have decided about the report. Without it the change can be saved.
      if (report.value) await loadReport().catch(() => {});
    } else fail(error);
  } finally {
    saving.value = false;
  }
}

/** Somebody else was faster: shows their values and keeps the edits of this form. */
async function takeOver(): Promise<void> {
  try {
    const next = await load();
    form.value = rebase(form.value, base.value, toForm(next));
    base.value = toForm(next);
    place.value = next;
    rebased.value = true;
  } catch (error) {
    fail(error);
  }
}

function createAnyway(): void {
  accepted.value = true;
  void save();
}

// Leaving

/** The search the user came from. */
const search = computed(() => ({ ...route.query, report: undefined }));
const back = computed(() => (props.id ? { name: 'place', params: { id: props.id }, query: search.value } : { name: 'discover', query: search.value }));

onBeforeRouteLeave(async () => {
  if (leaving || !changed.value.length) return true;
  const yes = await dialog.confirm({
    title: t('form.discard'),
    message: t('form.discardText'),
    confirmText: t('form.discardAction'),
    cancelText: t('action.back'),
    confirmVariant: 'danger',
  }).result;
  return yes === true;
});
const warn = (event: BeforeUnloadEvent) => changed.value.length && !leaving && event.preventDefault();
window.addEventListener('beforeunload', warn);
onBeforeUnmount(() => {
  window.removeEventListener('beforeunload', warn);
  clearTimeout(typing);
});
</script>

<template>
  <SplitLayout wide>
    <StateMessage v-if="loadError" icon="triangle-alert" :title="t('error.title')" :text="describe(loadError)">
      <CoarButton variant="secondary" icon-start="refresh-cw" @click="start">{{ t('action.reload') }}</CoarButton>
    </StateMessage>
    <div v-else-if="!ready" class="waiting"><CoarSpinner :label="t('coar.ui.button.loading')" /></div>
    <form v-else ref="panel" class="groups form" novalidate @submit.prevent="save">
      <h1 ref="heading" tabindex="-1">{{ place ? t('form.edit', { name: place.name }) : t('form.create') }}</h1>
      <ReportCard v-if="report" class="report" :report="report" />
      <CoarNotice v-if="rebased" variant="warning">{{ t('form.rebased') }}</CoarNotice>

      <section class="group">
        <h2>{{ t('form.basics') }}</h2>
        <div class="stack">
          <CoarFormField :label="t('attribute.name')" :error="problem('name')" required status-trigger="click">
            <CoarTextInput v-model="form.name" required />
          </CoarFormField>
          <div class="fields choices">
            <CoarFormField :label="t('attribute.category')" :error="problem('category')" required status-trigger="click">
              <CoarSelect v-model="form.category" :options="categories" :placeholder="t('form.choose')" searchable sort-groups="none" />
            </CoarFormField>
            <CoarFormField :label="t('attribute.operating_status')" :error="problem('operating_status')" status-trigger="click">
              <CoarSelect v-model="form.operating_status" :options="statuses" />
            </CoarFormField>
          </div>
          <div>
            <div class="fields">
              <CoarFormField :label="t('form.lat')" :error="problem('position')" required status-trigger="click">
                <CoarNumberInput v-model="form.position.lat" :min="-90" :max="90" :decimals="null" clamp-on-blur required />
              </CoarFormField>
              <CoarFormField :label="t('form.lon')" :error="problem('position')" required status-trigger="click">
                <CoarNumberInput v-model="form.position.lon" :min="-180" :max="180" :decimals="null" clamp-on-blur required />
              </CoarFormField>
            </div>
            <p class="muted">{{ t('map.pick') }}</p>
          </div>
        </div>
      </section>

      <section class="group">
        <div>
          <h2>{{ t('attribute.features') }}</h2>
          <p class="muted">{{ t('form.features.text') }}</p>
        </div>
        <CoarNotice v-if="problem('features')" variant="error">{{ problem('features') }}</CoarNotice>
        <div class="stack">
          <div v-for="feature in session.reference.features" :key="feature.key" role="group" :aria-label="feature[language]" class="stack">
            <CoarCheckbox :model-value="form.features.some((f) => f.key === feature.key)" :label="feature[language]" @update:model-value="toggleFeature(feature.key)" />
            <div v-for="chosen in form.features.filter((f) => f.key === feature.key)" :key="chosen.key" class="fields">
              <CoarFormField :label="t('form.features.de')"><CoarTextInput v-model="chosen.de" :maxlength="200" /></CoarFormField>
              <CoarFormField :label="t('form.features.en')"><CoarTextInput v-model="chosen.en" :maxlength="200" /></CoarFormField>
            </div>
          </div>
        </div>
      </section>

      <SimilarPlaces v-if="similar.length && !accepted" class="similar" :places="similar" :busy="saving" @create="createAnyway" />

      <section class="group">
        <h2>{{ t('attribute.address') }}</h2>
        <div class="stack">
          <CoarFormField :label="t('form.street')"><CoarTextInput v-model="form.address.street" /></CoarFormField>
          <div class="fields">
            <CoarFormField :label="t('form.postcode')"><CoarTextInput v-model="form.address.postcode" /></CoarFormField>
            <CoarFormField :label="t('form.locality')"><CoarTextInput v-model="form.address.locality" /></CoarFormField>
            <CoarFormField :label="t('form.region')"><CoarTextInput v-model="form.address.region" /></CoarFormField>
            <CoarFormField :label="t('form.country')" :error="problem('address')" status-trigger="click"><CoarTextInput v-model="form.address.country" /></CoarFormField>
          </div>
        </div>
      </section>

      <section class="group">
        <h2>{{ t('attribute.opening_hours') }}</h2>
        <CoarNotice v-if="problem('opening_hours')" :variant="submitted ? 'error' : 'info'">{{ problem('opening_hours') }}</CoarNotice>
        <ScheduleEditor v-model="form.opening_hours" />
      </section>

      <section class="group">
        <h2>{{ t('form.contact') }}</h2>
        <div class="stack">
          <CoarFormField :label="t('attribute.website')" :error="problem('website')" status-trigger="click"><CoarTextInput v-model="form.website" placeholder="https://" /></CoarFormField>
          <div class="fields">
            <CoarFormField :label="t('attribute.phone')" :error="problem('phone')" status-trigger="click"><CoarTextInput v-model="form.phone" /></CoarFormField>
            <CoarFormField :label="t('attribute.email')" :error="problem('email')" status-trigger="click"><CoarTextInput v-model="form.email" /></CoarFormField>
            <CoarFormField :label="t('attribute.visit_minutes')" :error="problem('visit_minutes')" status-trigger="click">
              <CoarNumberInput v-model="form.visit_minutes" :min="1" :max="1440" :suffix="t('form.minutes')" clamp-on-blur clearable />
            </CoarFormField>
          </div>
          <CoarFormField :label="t('attribute.aliases')" :hint="t('form.aliasesHint')" :error="problem('aliases')" status-trigger="click"><CoarTextInput v-model="form.aliases" :rows="2" /></CoarFormField>
          <div class="fields">
            <CoarFormField :label="t('form.shortDescription.de')"><CoarTextInput v-model="form.short_description.de" :maxlength="250" /></CoarFormField>
            <CoarFormField :label="t('form.shortDescription.en')" :error="problem('short_description')" status-trigger="click"><CoarTextInput v-model="form.short_description.en" :maxlength="250" /></CoarFormField>
          </div>
          <CoarFormField :label="t('attribute.description')" :error="problem('description')" status-trigger="click"><CoarTextInput v-model="form.description" :rows="3" /></CoarFormField>
        </div>
      </section>

      <section class="group">
        <div>
          <h2>{{ t('attribute.image') }}</h2>
          <p class="muted">{{ t('form.image.text') }}</p>
        </div>
        <div class="stack">
          <CoarFormField :label="t('form.image.url')" :error="problem('image')" status-trigger="click"><CoarTextInput v-model="form.image.url" placeholder="https://" /></CoarFormField>
          <CoarFormField :label="t('form.image.page')"><CoarTextInput v-model="form.image.page" placeholder="https://" /></CoarFormField>
          <div class="fields">
            <CoarFormField :label="t('form.image.author')"><CoarTextInput v-model="form.image.author" /></CoarFormField>
            <CoarFormField :label="t('form.image.license')"><CoarTextInput v-model="form.image.license" placeholder="CC BY-SA 4.0" /></CoarFormField>
          </div>
          <CoarFormField :label="t('form.image.licenseUrl')"><CoarTextInput v-model="form.image.licenseUrl" placeholder="https://" /></CoarFormField>
        </div>
      </section>

      <section class="group">
        <div>
          <h2>{{ t('form.origin') }}</h2>
          <p class="muted">{{ t('form.originText') }}</p>
        </div>
        <div class="stack">
          <CoarFormField :label="t('form.url')"><CoarTextInput v-model="options.url" placeholder="https://" /></CoarFormField>
          <CoarFormField :label="t('form.note')"><CoarTextInput v-model="options.note" /></CoarFormField>
          <div class="fields">
            <DateField v-model="options.observedOn" :label="t('form.observedOn')" />
            <DateField v-model="options.validUntil" :label="t('form.validUntil')" />
          </div>
          <div>
            <CoarCheckbox v-model="options.pinned" :label="t('form.pinned')" />
            <p class="muted">{{ t('form.pinnedHint') }}</p>
          </div>
        </div>
      </section>

      <footer>
        <CoarNotice v-if="refusal" variant="error">{{ describe(refusal) }}</CoarNotice>
        <div class="row">
          <StatusText v-if="submitted && changed.length && Object.keys(problems).length" tone="error" role="status" class="changes">{{ t('form.check') }}</StatusText>
          <span v-else class="muted changes">{{ changed.length ? t('form.changes', { names: changed.map((a) => t(`attribute.${a}`)).join(', ') }) : t('form.noChanges') }}</span>
          <CoarButton variant="secondary" :to="back">{{ t('action.cancel') }}</CoarButton>
          <CoarButton type="submit" :loading="saving" :disabled="!changed.length">{{ t('action.save') }}</CoarButton>
        </div>
      </footer>
    </form>
    <template #map>
      <PlaceMap ref="map" v-model:picked="position" :places="similarMarkers" picking />
    </template>
  </SplitLayout>
</template>

<style scoped>
.form {
  padding: 16px 16px 0;
}

.report {
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-secondary);
}

.waiting {
  display: grid;
  place-items: center;
  height: 200px;
}

.fields {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(170px, 1fr));
  gap: var(--coar-spacing-m);
}

/* A select cuts a text that is longer than itself. */
.choices {
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
}

footer {
  position: sticky;
  z-index: 2;
  bottom: 0;
  display: grid;
  gap: 8px;
  margin: 0 -16px;
  padding: 12px 16px;
  border-top: 1px solid var(--coar-border-neutral-tertiary);
  background: var(--coar-background-neutral-primary);
}

.changes {
  flex: 1;
  min-width: 120px;
}
</style>
