<script setup lang="ts">
import { CoarTag } from '@cocoar/vue-ui';
import { computed } from 'vue';
import { type RouteLocationRaw, RouterLink } from 'vue-router';
import type { PlaceSummary } from '../api/contracts';
import { addressLine } from '../domain/attributes';
import { useText } from '../i18n';
import CategorySymbol from './CategorySymbol.vue';
import { useCategoryName } from './category-name';

const props = defineProps<{ place: PlaceSummary; to?: RouteLocationRaw; target?: string; highlighted?: boolean; label?: string }>();

const { t, distance } = useText();
const categoryName = useCategoryName();
const details = computed(() => [categoryName(props.place.category), addressLine(props.place.address)].filter(Boolean).join(' · '));
const closed = computed(() => props.place.operatingStatus === 'temporarily_closed' || props.place.operatingStatus === 'permanently_closed');
</script>

<template>
  <component :is="to ? RouterLink : 'div'" :to="to" :target="target" class="place" :class="{ highlighted }">
    <CategorySymbol :category="place.category" :label="label" />
    <span class="text">
      <span class="name">{{ place.name }}</span>
      <span class="details">{{ details }}</span>
      <span v-if="closed || place.conflicts.length" class="row tags">
        <CoarTag v-if="closed" size="s" variant="neutral">{{ t(`operating.${place.operatingStatus}`) }}</CoarTag>
        <CoarTag v-if="place.conflicts.length" size="s" variant="warning">{{ t('place.conflict') }}</CoarTag>
      </span>
      <slot />
    </span>
    <span v-if="place.metres != null" class="muted">{{ distance(place.metres) }}</span>
  </component>
</template>

<style scoped>
.place {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  gap: 12px;
  min-height: 52px;
  padding: 8px;
  border-radius: var(--coar-control-radius);
  color: inherit;
  text-decoration: none;
}

a.place:hover,
.highlighted {
  background: var(--coar-background-neutral-tertiary);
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

.details {
  color: var(--coar-text-neutral-secondary);
  font-size: 13px;
}

.tags {
  gap: 4px;
  margin-top: 2px;
}
</style>
