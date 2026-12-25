<script setup lang="ts">
import { CoarButton, CoarIcon, CoarTextInput, useToast } from '@cocoar/vue-ui';
import { computed, onMounted, ref, shallowRef, useTemplateRef, watch } from 'vue';
import { useRouter } from 'vue-router';
import { api } from '../api/client';
import type { OverviewAnswer, PlaceSummary, Position } from '../api/contracts';
import OpenState from '../components/OpenState.vue';
import PlaceMap from '../components/PlaceMap.vue';
import PlacePicture from '../components/PlacePicture.vue';
import SearchPreview from '../components/SearchPreview.vue';
import { useCategoryName } from '../components/category-name';
import { inLanguage } from '../domain/attributes';
import { longestWord } from '../domain/names';
import { type Bounds, EVERYTHING, type SearchState, toQuery } from '../domain/search';
import { walkMinutes } from '../domain/walk';
import { useFeedback } from '../feedback';
import { type TextKey, useText } from '../i18n';
import { storeView, storedView } from '../map/view';
import { PositionError, askPosition, knownPosition } from '../position';
import { type Region, covered, isIn, regions } from '../regions';
import { toMap } from '../search-session';

const router = useRouter();
const toast = useToast();
const { t, counted, number, language } = useText();
const { fail } = useFeedback();
const categoryName = useCategoryName();
const map = useTemplateRef('map');

/** Kinds of places that make somebody want to go out, in the order to show them. */
const THEMES = ['pub', 'museum', 'market', 'theatre', 'historic_site', 'gallery', 'park', 'cafe'] as const;
/** What somebody drops in at without a plan. */
const VISIT = 'pub,bar,cafe,market,museum,gallery,park,attraction,historic_site';
/** Metres: about twenty minutes on foot. */
const WALK = 1200;

const region = shallowRef<Region | undefined>(covered(storedView()?.center));
const title = computed(() => region.value?.name ?? t('app.name'));
const others = computed(() => regions().filter((r) => r.key !== region.value?.key));
const overview = shallowRef<OverviewAnswer | null>(null);
const known = shallowRef<PlaceSummary[]>([]);
const near = shallowRef<PlaceSummary[] | null>(null);
const hidden = shallowRef<PlaceSummary[]>([]);
/** Where the user is, when they shared it and it is a place the catalog knows. */
const here = shallowRef<Position | null>(null);
/** The map starts once it knows where. */
const placed = ref(false);

const text = ref('');
const markers = computed(() => known.value.map(toMap));
const themes = computed(() =>
  THEMES.flatMap((key) => {
    const category = overview.value?.categories.find((c) => c.key === key);
    return category?.count ? [{ ...category, name: t(`home.theme.${key}`) }] : [];
  }).slice(0, 5),
);

const find = (part: Partial<SearchState>) => ({ name: 'discover', query: toQuery({ ...EVERYTHING, ...part }) });
const everywhere = computed<Partial<SearchState>>(() => ({ area: region.value?.bounds ?? null }));
const open = (id: string) => ({ name: 'place', params: { id } });

function ask(): void {
  const q = text.value.trim();
  void router.push(q ? find({ q }) : find({ area: map.value?.area() ?? null }));
}

const question = useTemplateRef('question');
/** The preview shows while the focus is in the field or in the preview itself. */
const asking = ref(false);
watch(text, () => (asking.value = true));

function left({ relatedTarget }: FocusEvent): void {
  // A result that leads to another page loses the focus when this one is gone already.
  if (!question.value?.contains(relatedTarget as Node | null)) asking.value = false;
}

/** The arrows lead from the field through the results and back. */
function step(event: KeyboardEvent, by: number): void {
  const stops = [...question.value!.querySelectorAll<HTMLElement>('input, .preview :is(a, button)')];
  const next = stops[stops.indexOf(document.activeElement as HTMLElement) + by];
  if (stops.length === 1) return;
  event.preventDefault();
  next?.focus();
}

function dismiss(): void {
  question.value!.querySelector('input')!.focus();
  asking.value = false;
}

async function askNearby(): Promise<void> {
  try {
    void router.push(find({ near: await askPosition() }));
  } catch (error) {
    if (error instanceof PositionError) toast.info(t(error.denied ? 'position.denied' : 'position.unknown'));
    else fail(error);
  }
}

/** Starts in the middle of the best known places: the middle of a region is often a suburb. */
async function goTo(to: Region): Promise<void> {
  const { items } = await api.search({ bbox: to.bounds.join(','), limit: 60 });
  const middle = (values: number[]) => values.sort((a, b) => a - b)[values.length >> 1];
  const [lat, lon] = [middle(items.map((p) => p.position.lat)), middle(items.map((p) => p.position.lon))];
  const [west, south, east, north] = to.bounds;
  storeView({ center: { lat: lat ?? (south + north) / 2, lon: lon ?? (west + east) / 2 }, zoom: 13.6 });
}

let latest = 0;
/** The best known places the map shows, and what is open around its middle. */
async function look(area: Bounds): Promise<void> {
  const mine = ++latest;
  const from = here.value ?? map.value?.center() ?? null;
  const [there, around] = await Promise.all([
    api.search({ bbox: area.join(','), at: 'now', limit: 80 }),
    from ? api.search({ ...from, radius: WALK, category: VISIT, opening: 'open', at: 'now', limit: 60 }) : null,
  ]);
  if (mine !== latest) return;
  known.value = there.items;
  const certain = (around?.items ?? []).filter((p) => !p.positionDoubtful);
  near.value = [...certain.filter((p) => p.image), ...certain.filter((p) => !p.image)].slice(0, 6).sort((a, b) => a.metres! - b.metres!);
}

let resting: ReturnType<typeof setTimeout> | undefined;
function moved(area: Bounds): void {
  clearTimeout(resting);
  resting = setTimeout(() => look(area).catch(fail), 250);
}

async function start(): Promise<void> {
  const to = region.value;
  if (!to) return void (placed.value = true);
  if (!isIn(to, storedView()?.center)) await goTo(to);
  placed.value = true;
  api.search({ feature: 'speakeasy', bbox: to.bounds.join(','), at: 'now', limit: 6 }).then((answer) => (hidden.value = answer.items), fail);
}

async function change(to: Region): Promise<void> {
  try {
    placed.value = false;
    region.value = to;
    known.value = hidden.value = [];
    near.value = null;
    await start();
  } catch (error) {
    fail(error);
  }
}

onMounted(async () => {
  api.overview().then((answer) => (overview.value = answer), fail);
  const position = await Promise.race([knownPosition(), new Promise<null>((resolve) => setTimeout(resolve, 1500, null))]);
  if (position && regions().some((r) => isIn(r, position))) here.value = position;
  await start().catch(fail);
});

const hint = (place: PlaceSummary) => inLanguage(place.features.find((f) => f.key === 'speakeasy')?.note, language.value);
const from = computed<TextKey>(() => (here.value ? 'home.from.here' : 'home.from.map'));
</script>

<template>
  <div class="home">
    <section class="hero">
      <PlaceMap v-if="placed" ref="map" class="chart" embedded :covered="400" :places="markers" @select="(id) => router.push(open(id))" @moved="moved" @vue:mounted="map && moved(map.area())" />
      <form class="cartouche" role="search" @submit.prevent="ask">
        <h1 class="display" :style="{ '--longest': longestWord(title) }">{{ title }}</h1>
        <p v-if="overview" class="quiet num">{{ overview.places ? counted('home.places', overview.places) : t('home.nothing') }}</p>
        <label class="visually-hidden" for="question">{{ t('home.ask') }}</label>
        <div ref="question" class="question" @focusin="asking = true" @focusout="left" @keydown.down="step($event, 1)" @keydown.up="step($event, -1)" @keydown.esc="dismiss">
          <CoarTextInput id="question" v-model="text" size="l" :placeholder="t('search.placeholder')" autocomplete="off" clearable>
            <template #prefix><CoarIcon name="search" size="m" /></template>
          </CoarTextInput>
          <SearchPreview v-if="asking && text.trim().length > 1" class="preview" :text="text.trim()" :center="() => map?.center() ?? null" @all="ask" />
        </div>
        <div class="row">
          <CoarButton size="s" variant="secondary" icon-start="clock" type="button" @click="router.push(find({ open: 'yes', area: map?.area() ?? null }))">{{ t('search.open.now') }}</CoarButton>
          <CoarButton size="s" variant="secondary" icon-start="locate-fixed" type="button" @click="askNearby">{{ t('search.near') }}</CoarButton>
        </div>
        <p v-if="others.length" class="row quiet">
          {{ t('home.others') }}
          <CoarButton v-for="other in others" :key="other.key" size="xs" variant="ghost" type="button" @click="change(other)">{{ other.name }}</CoarButton>
        </p>
      </form>
    </section>

    <div class="content">
      <section v-if="themes.length">
        <h2 class="section">{{ t('home.themes') }}</h2>
        <ul class="themes">
          <li v-for="theme in themes" :key="theme.key">
            <RouterLink class="theme" :to="find({ ...everywhere, categories: [theme.key] })">
              <PlacePicture class="cover" :image="theme.image" :category="theme.key" large />
              <span class="place-name">{{ theme.name }}</span>
              <span class="quiet num">{{ number(theme.count) }}</span>
            </RouterLink>
          </li>
        </ul>
        <p class="quiet credit">{{ t('home.pictures') }}</p>
      </section>

      <div class="two" :class="{ one: !hidden.length }">
        <section v-if="near">
          <h2 class="section">{{ t('home.open') }}</h2>
          <p class="quiet">{{ t(near.length ? from : 'home.noneOpen') }}</p>
          <ul class="near">
            <li v-for="place in near" :key="place.id">
              <RouterLink class="visit" :to="open(place.id)">
                <PlacePicture class="shot" :image="place.image" :category="place.category" />
                <span class="words"><span class="place-name">{{ place.name }}</span><span class="quiet">{{ categoryName(place.category) }}</span></span>
                <span class="words end"><OpenState :opening="place.opening" /><span class="quiet num">{{ t('walk.short', { count: walkMinutes(place.metres!) }) }}</span></span>
              </RouterLink>
            </li>
          </ul>
        </section>
        <section v-if="hidden.length">
          <h2 class="section">{{ t('home.hidden') }}</h2>
          <p class="quiet">{{ t('home.hiddenText') }}</p>
          <ul class="doors">
            <li v-for="place in hidden" :key="place.id">
              <RouterLink class="door" :to="open(place.id)">
                <span class="place-name">{{ place.name }}</span>
                <span class="quiet">{{ hint(place) ?? categoryName(place.category) }}</span>
              </RouterLink>
            </li>
          </ul>
          <CoarButton size="s" variant="ghost" icon-end="arrow-right" :to="find({ ...everywhere, features: ['speakeasy'] })">{{ t('home.all') }}</CoarButton>
        </section>
      </div>
    </div>
  </div>
</template>

<style scoped>
.home {
  height: 100%;
  overflow: auto;
}

.quiet {
  color: var(--coar-text-neutral-secondary);
  text-wrap: balance;
}

.hero {
  position: relative;
  height: clamp(440px, 62vh, 620px);
  border-bottom: 1px solid var(--coar-border-neutral-tertiary);
  background: var(--chart-land);
}

.cartouche {
  container-type: inline-size;
  position: absolute;
  /* The preview reaches over what follows the chart. */
  z-index: 1;
  top: 50%;
  left: max(24px, calc((100% - 1240px) / 2 + 24px));
  display: grid;
  gap: var(--coar-spacing-m);
  width: 400px;
  padding: 28px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
  box-shadow: var(--coar-shadow-l);
  transform: translateY(-50%);
}

.question {
  position: relative;
}

.preview {
  position: absolute;
  z-index: 1;
  top: calc(100% + 6px);
  right: 0;
  left: 0;
}

.cartouche h1 {
  margin-bottom: -6px;
}

.content {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 56px;
  max-width: 1240px;
  margin: 0 auto;
  padding: 48px 24px 80px;
}

.themes {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: var(--coar-spacing-m);
  margin-top: var(--coar-spacing-m);
}

.theme {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: baseline;
  gap: 10px 8px;
  border-radius: var(--coar-card-radius);
  color: inherit;
  text-decoration: none;
}

.theme .place-name {
  font-size: 19px;
}

.cover {
  grid-column: 1 / -1;
  aspect-ratio: 4 / 5;
  border-radius: var(--coar-card-radius);
}

.cover :deep(img) {
  transition: transform 500ms var(--coar-ease-out);
}

.theme:hover :deep(img) {
  transform: scale(1.035);
}

.credit {
  margin-top: 10px;
  font-size: 13px;
}

.two {
  display: grid;
  grid-template-columns: minmax(0, 1.35fr) minmax(0, 1fr);
  align-items: start;
  gap: 64px;
}

.two.one {
  grid-template-columns: minmax(0, 1fr);
}

.near {
  display: grid;
  gap: 4px;
  margin-top: var(--coar-spacing-m);
}

.visit {
  display: grid;
  grid-template-columns: 72px minmax(0, 1fr) auto;
  align-items: center;
  gap: var(--coar-spacing-m);
  padding: 10px 16px 10px 10px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
  color: inherit;
  text-decoration: none;
  transition: background var(--coar-duration-fast);
}

.visit:hover,
.door:hover {
  background: var(--coar-background-neutral-tertiary);
}

.shot {
  width: 72px;
  height: 56px;
  border-radius: var(--coar-card-radius);
}

.words {
  display: grid;
}

.words .place-name,
.door .place-name {
  font-size: 18px;
}

.end {
  justify-items: end;
  font-size: 15px;
}

.doors {
  margin: var(--coar-spacing-m) 0 var(--coar-spacing-s);
  border-top: 1px solid var(--coar-border-neutral-secondary);
}

.doors li {
  border-bottom: 1px solid var(--coar-border-neutral-tertiary);
}

.door {
  display: grid;
  gap: 2px;
  padding: 12px 6px;
  color: inherit;
  text-decoration: none;
}

.home a:focus-visible {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
  outline-offset: 2px;
}

@media (max-width: 1000px) {
  .two {
    grid-template-columns: minmax(0, 1fr);
    gap: 48px;
  }
}

@media (max-width: 760px) {
  .hero {
    display: flex;
    flex-direction: column;
    height: auto;
    border: 0;
    background: none;
  }

  .chart {
    height: 250px;
  }

  /* Above the part of the chart that the cartouche covers. */
  .chart :deep(:is(.zoom, .maplibregl-ctrl-bottom-right)) {
    translate: 0 -36px;
  }

  .cartouche {
    position: relative;
    top: auto;
    left: auto;
    width: auto;
    margin: -36px 8px 0;
    padding: 20px;
    transform: none;
  }

  .content {
    gap: 44px;
    padding: 36px 16px 48px;
  }

  /* One line to swipe through. */
  .themes {
    display: flex;
    margin-inline: -16px;
    padding-inline: 16px;
    overflow-x: auto;
    scrollbar-width: none;
  }

  .themes li {
    flex: 0 0 150px;
  }
}
</style>
