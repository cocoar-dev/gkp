<script setup lang="ts">
import { CoarButton, CoarCheckbox, CoarPopover, CoarSwitch } from '@cocoar/vue-ui';
import { computed } from 'vue';
import { useText } from '../i18n';
import { session } from '../session';

/** `selected` holds categories and groups. A group stands for all of its categories. */
const props = defineProps<{ selected: string[]; includeClosed: boolean }>();
const emit = defineEmits<{ change: [part: { categories?: string[]; includeClosed?: boolean }] }>();

const { t, language } = useText();
const groups = computed(() =>
  session.reference.groups.map((group) => ({ ...group, categories: session.reference.categories.filter((c) => c.group === group.key) })),
);

function toggle(key: string, group?: string): void {
  // Asking for one category narrows its group, and the group covers its categories.
  const covered = group ? [group] : session.reference.categories.filter((c) => c.group === key).map((c) => c.key);
  const rest = props.selected.filter((k) => k !== key && !covered.includes(k));
  emit('change', { categories: props.selected.includes(key) ? rest : [...rest, key] });
}
</script>

<template>
  <div class="filter">
    <CoarPopover mode="click">
      <CoarButton variant="secondary" size="s" icon-start="filter">
        {{ selected.length ? t('search.filterCount', { count: selected.length }) : t('search.filter') }}
      </CoarButton>
      <template #content>
        <div class="all">
          <CoarSwitch :model-value="includeClosed" :label="t('search.includeClosed')" size="s" @update:model-value="emit('change', { includeClosed: $event })" />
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
      <button
        v-for="group in groups"
        :key="group.key"
        type="button"
        class="chip"
        :class="{ partly: group.categories.some((c) => selected.includes(c.key)) }"
        :aria-pressed="selected.includes(group.key)"
        @click="toggle(group.key)"
      >
        <span aria-hidden="true">{{ group.emoji }}</span> {{ group[language] }}
      </button>
    </div>
    <CoarButton v-if="selected.length || includeClosed" variant="ghost" size="s" @click="emit('change', { categories: [], includeClosed: false })">{{ t('search.clear') }}</CoarButton>
  </div>
</template>

<style scoped>
.filter {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}

/* One line to swipe through, fading where it goes on. The button in front of it has them all. */
.groups {
  display: flex;
  flex: 1;
  gap: 6px;
  min-width: 0;
  overflow-x: auto;
  padding: 2px 32px 2px 2px;
  scrollbar-width: none;
  mask-image: linear-gradient(to left, transparent, #000 32px);
}

.chip {
  flex: none;
  min-height: 32px;
  padding: 0 12px;
  border: 1px solid var(--coar-border-neutral-tertiary);
  border-radius: 999px;
  background: var(--coar-background-neutral-primary);
  color: inherit;
  font: 500 13px/1 var(--coar-font-family-body);
  cursor: pointer;
}

.coar-mobile .chip {
  min-height: 40px;
}

.chip:hover,
.chip.partly {
  border-color: var(--coar-background-accent-primary);
}

.chip:focus-visible {
  outline: 2px solid var(--coar-focus-color);
  outline-offset: 1px;
}

.chip[aria-pressed='true'] {
  border-color: transparent;
  background: var(--coar-background-accent-primary);
  color: var(--coar-text-on-accent);
}

.all {
  display: grid;
  gap: 16px;
  width: min(320px, calc(100vw - 32px));
  max-height: var(--coar-popover-max-height);
  overflow: auto;
  padding: 16px;
}

fieldset {
  display: grid;
  gap: 8px;
  margin: 0;
  padding: 0;
  border: 0;
}

legend {
  margin-bottom: 6px;
  font-weight: 600;
}
</style>
