<script setup lang="ts">
import { computed } from 'vue';
import { type RouteLocationRaw, RouterLink } from 'vue-router';
import type { PlaceSummary } from '../api/contracts';
import { addressLine, inLanguage } from '../domain/attributes';
import { useText } from '../i18n';
import CategorySymbol from './CategorySymbol.vue';
import StatusText from './StatusText.vue';
import { useCategoryName } from './category-name';
import { useFeatureText } from './feature-text';

const props = defineProps<{ place: PlaceSummary; to?: RouteLocationRaw; target?: string; highlighted?: boolean; label?: string }>();

const { t, language, distance } = useText();
const categoryName = useCategoryName();
const featureText = useFeatureText();
const details = computed(() => [categoryName(props.place.category), addressLine(props.place.address)].filter(Boolean).join(' · '));
const about = computed(() => inLanguage(props.place.shortDescription, language.value));
const closed = computed(() => props.place.operatingStatus === 'temporarily_closed' || props.place.operatingStatus === 'permanently_closed');
</script>

<template>
  <component :is="to ? RouterLink : 'div'" :to="to" :target="target" class="place" :class="{ highlighted }">
    <CategorySymbol :category="place.category" :label="label" />
    <span class="text">
      <span class="name">{{ place.name }}</span>
      <span v-if="about" class="about">{{ about }}</span>
      <span v-if="place.features.length" class="about">{{ place.features.map(featureText).join(' · ') }}</span>
      <span class="details">{{ details }}</span>
      <span v-if="closed || place.positionDoubtful || place.conflicts.length" class="row states">
        <StatusText v-if="closed">{{ t(`operating.${place.operatingStatus}`) }}</StatusText>
        <StatusText v-if="place.positionDoubtful" tone="warning">{{ t('place.doubtful') }}</StatusText>
        <StatusText v-if="place.conflicts.length" tone="warning">{{ t('place.conflict') }}</StatusText>
      </span>
      <slot />
    </span>
    <span v-if="place.metres != null" class="muted num">{{ distance(place.metres) }}</span>
  </component>
</template>

<style scoped>
.place {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  gap: 12px;
  min-height: 52px;
  padding: 6px 12px;
  border-radius: var(--coar-radius-xl);
  color: inherit;
  text-decoration: none;
}

a.place:hover,
.highlighted {
  background: var(--coar-background-neutral-tertiary);
}

/* Inside, so that neither the next row nor the scroll area cuts it off. */
a.place:focus-visible {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
  outline-offset: calc(var(--coar-focus-width) * -1);
}

.text {
  display: grid;
  align-content: center;
  gap: 2px;
}

.name {
  font-weight: 600;
  overflow-wrap: anywhere;
}

.about,
.details {
  font-size: var(--coar-ui-font-size);
}

.details {
  color: var(--coar-text-neutral-secondary);
}

.states {
  gap: 0 12px;
}
</style>
