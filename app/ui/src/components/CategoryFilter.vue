<script setup lang="ts">
import { CoarButton, CoarCheckbox, CoarPopover, CoarSwitch } from '@cocoar/vue-ui';
import { computed } from 'vue';
import { useText } from '../i18n';
import { session } from '../session';

/** `selected` holds categories and groups. A group stands for all of its categories. */
const props = defineProps<{ selected: string[]; features: string[]; includeClosed: boolean }>();
const emit = defineEmits<{ change: [part: { categories?: string[]; features?: string[]; includeClosed?: boolean }] }>();

const { t, language } = useText();
const count = computed(() => props.selected.length + props.features.length);
const groups = computed(() =>
  session.reference.groups.map((group) => ({ ...group, categories: session.reference.categories.filter((c) => c.group === group.key) })),
);

/** A group with only some of its categories chosen looks chosen a little. */
function chip(group: { key: string; categories: { key: string }[] }) {
  if (props.selected.includes(group.key)) return 'primary';
  return group.categories.some((c) => props.selected.includes(c.key)) ? 'tertiary' : 'secondary';
}

function toggle(key: string, group?: string): void {
  // Asking for one category narrows its group, and the group covers its categories.
  const covered = group ? [group] : session.reference.categories.filter((c) => c.group === key).map((c) => c.key);
  const rest = props.selected.filter((k) => k !== key && !covered.includes(k));
  emit('change', { categories: props.selected.includes(key) ? rest : [...rest, key] });
}

function toggleFeature(key: string): void {
  emit('change', { features: props.features.includes(key) ? props.features.filter((k) => k !== key) : [...props.features, key] });
}
</script>

<template>
  <div class="filter">
    <CoarPopover mode="click">
      <CoarButton variant="secondary" size="s" icon-start="filter">
        {{ count ? t('search.filterCount', { count }) : t('search.filter') }}
      </CoarButton>
      <template #content>
        <div class="all">
          <CoarSwitch :model-value="includeClosed" :label="t('search.includeClosed')" size="s" @update:model-value="emit('change', { includeClosed: $event })" />
          <fieldset>
            <legend>{{ t('attribute.features') }}</legend>
            <CoarCheckbox
              v-for="feature in session.reference.features"
              :key="feature.key"
              size="s"
              :model-value="features.includes(feature.key)"
              :label="feature[language]"
              @update:model-value="toggleFeature(feature.key)"
            />
          </fieldset>
          <fieldset v-for="group in groups" :key="group.key">
            <legend>{{ group.emoji }} {{ group[language] }}</legend>
            <CoarCheckbox v-if="group.categories.length > 1" size="s" :model-value="selected.includes(group.key)" :label="t('search.allOf', { group: group[language] })" @update:model-value="toggle(group.key)" />
            <CoarCheckbox
              v-for="category in group.categories"
              :key="category.key"
              size="s"
              :model-value="selected.includes(category.key) || selected.includes(group.key)"
              :label="category[language]"
              @update:model-value="toggle(category.key, group.key)"
            />
          </fieldset>
        </div>
      </template>
    </CoarPopover>
    <div class="groups">
      <CoarButton v-for="group in groups" :key="group.key" size="s" :variant="chip(group)" :aria-pressed="selected.includes(group.key)" @click="toggle(group.key)">
        <span aria-hidden="true">{{ group.emoji }}</span> {{ group[language] }}
      </CoarButton>
    </div>
    <CoarButton v-if="count || includeClosed" variant="ghost" size="s" @click="emit('change', { categories: [], features: [], includeClosed: false })">{{ t('search.clear') }}</CoarButton>
  </div>
</template>

<style scoped>
.filter {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--coar-spacing-s);
}

/* One line to swipe through, fading where it goes on. The button in front of it has them all. */
.groups {
  display: flex;
  flex: 1;
  gap: 6px;
  min-width: 0;
  overflow-x: auto;
  /* Room for the focus ring. */
  padding: 4px 32px 4px 4px;
  scrollbar-width: none;
  mask-image: linear-gradient(to left, transparent, #000 32px);
}

.groups > * {
  flex: none;
}

.all {
  display: grid;
  gap: var(--coar-spacing-m);
  width: min(320px, calc(100vw - 32px));
  max-height: var(--coar-popover-max-height);
  overflow: auto;
  padding: var(--coar-spacing-m);
}

fieldset {
  display: grid;
  gap: var(--coar-spacing-s);
  margin: 0;
  padding: 0;
  border: 0;
}

legend {
  margin-bottom: 6px;
  font-weight: 600;
}
</style>
