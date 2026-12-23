<script setup lang="ts">
import { CoarButton, CoarCheckbox, CoarIcon, CoarPopover, CoarSwitch } from '@cocoar/vue-ui';
import { computed } from 'vue';
import { useText } from '../i18n';
import { categorySign, groupSign } from '../icons';
import { session } from '../session';

/** `selected` holds categories and groups. A group stands for all of its categories. */
const props = defineProps<{ selected: string[]; features: string[]; includeClosed: boolean }>();
const emit = defineEmits<{ change: [part: { categories?: string[]; features?: string[]; includeClosed?: boolean }] }>();

const { t, language } = useText();
const count = computed(() => props.selected.length + props.features.length);
const groups = computed(() =>
  session.reference.groups.map((group) => ({ ...group, categories: session.reference.categories.filter((c) => c.group === group.key) })),
);

/** What is chosen, each to be taken back by a click. */
const chosen = computed(() => {
  const { categories, features } = session.reference;
  return [
    ...props.selected.flatMap((key) => {
      const group = groups.value.find((g) => g.key === key);
      const known = group ?? categories.find((c) => c.key === key);
      return known ? [{ key, name: known[language.value], sign: group ? groupSign(key) : categorySign(key), remove: () => toggle(key) }] : [];
    }),
    ...props.features.flatMap((key) => {
      const known = features.find((f) => f.key === key);
      return known ? [{ key, name: known[language.value], sign: 'sparkles', remove: () => toggleFeature(key) }] : [];
    }),
  ];
});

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
  <CoarPopover mode="click">
    <CoarButton variant="secondary" size="s" icon-start="sliders-horizontal">
      {{ count ? t('search.filterCount', { count }) : t('search.filter') }}
    </CoarButton>
    <template #content>
      <div class="all">
        <CoarSwitch :model-value="includeClosed" :label="t('search.includeClosed')" size="s" @update:model-value="emit('change', { includeClosed: $event })" />
        <fieldset>
          <legend><CoarIcon name="sparkles" size="s" /> {{ t('attribute.features') }}</legend>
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
          <legend><CoarIcon :name="groupSign(group.key)" size="s" /> {{ group[language] }}</legend>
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
  <CoarButton v-for="part in chosen" :key="part.key" size="s" variant="tertiary" :icon-start="part.sign" icon-end="x" :aria-label="t('search.without', { name: part.name })" @click="part.remove">{{ part.name }}</CoarButton>
</template>

<style scoped>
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
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 6px;
  font-weight: 600;
}
</style>
