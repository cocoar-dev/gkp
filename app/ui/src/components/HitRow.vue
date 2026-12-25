<script setup lang="ts">
import { CoarTag } from '@cocoar/vue-ui';
import { computed } from 'vue';
import type { RouteLocationRaw } from 'vue-router';
import type { PlaceSummary } from '../api/contracts';
import { inLanguage } from '../domain/attributes';
import { walkMinutes } from '../domain/walk';
import { useText } from '../i18n';
import OpenState from './OpenState.vue';
import PlacePicture from './PlacePicture.vue';
import StatusText from './StatusText.vue';
import { useCategoryName } from './category-name';
import { useFeatureText } from './feature-text';

/** A place that a search found. */
const props = defineProps<{
  place: PlaceSummary;
  to: RouteLocationRaw;
  highlighted?: boolean;
  /** The search was about a moment and not about now. */
  moment?: boolean;
  /** Its distances are from where the user is. */
  walk?: boolean;
  /** Only what tells it from others, for a short list. */
  compact?: boolean;
}>();

const { t, language } = useText();
const categoryName = useCategoryName();
const featureText = useFeatureText();
const kind = computed(() => [categoryName(props.place.category), props.place.address?.street].filter(Boolean).join(', '));
const about = computed(() => inLanguage(props.place.shortDescription, language.value));
</script>

<template>
  <RouterLink :to="to" class="hit" :class="{ highlighted, compact }">
    <PlacePicture :image="place.image" :category="place.category" class="shot" />
    <span class="words">
      <span class="place-name">{{ place.name }}</span>
      <span class="line">{{ kind }}</span>
      <span v-if="about && !compact" class="line about">{{ about }}</span>
      <span class="now">
        <OpenState :opening="place.opening" :operating-status="place.operatingStatus" :moment="moment" />
        <span v-if="walk && place.metres != null" class="num">{{ t('walk.minutes', { count: walkMinutes(place.metres) }) }}</span>
      </span>
      <span v-if="place.positionDoubtful || place.conflicts.length" class="now">
        <StatusText v-if="place.positionDoubtful" tone="warning">{{ t('place.doubtful') }}</StatusText>
        <StatusText v-if="place.conflicts.length" tone="warning">{{ t('place.conflict') }}</StatusText>
      </span>
      <template v-if="!compact">
        <CoarTag v-for="feature in place.features" :key="feature.key" size="s" variant="accent" class="feature">{{ featureText(feature) }}</CoarTag>
      </template>
      <slot />
    </span>
  </RouterLink>
</template>

<style scoped>
.hit {
  display: grid;
  grid-template-columns: 104px minmax(0, 1fr);
  align-items: center;
  gap: 14px;
  padding: 10px;
  border-radius: var(--coar-card-radius);
  color: inherit;
  font-size: 15px;
  text-decoration: none;
}

.hit:hover,
.highlighted {
  background: var(--coar-background-neutral-tertiary);
}

.highlighted .place-name {
  color: var(--coar-text-accent-primary);
}

/* Inside, so that neither the next row nor the scroll area cuts it off. */
.hit:focus-visible {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
  outline-offset: calc(var(--coar-focus-width) * -1);
}

.shot {
  width: 104px;
  height: 84px;
}

.compact {
  grid-template-columns: 72px minmax(0, 1fr);
  padding: 6px;
}

.compact .shot {
  width: 72px;
  height: 60px;
}

.words {
  display: grid;
  justify-items: start;
  gap: 1px;
}

.place-name {
  font-size: 18px;
}

.line {
  max-width: 100%;
  overflow: hidden;
  color: var(--coar-text-neutral-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.now {
  display: flex;
  flex-wrap: wrap;
  gap: 0 14px;
  color: var(--coar-text-neutral-secondary);
}

.feature {
  max-width: 100%;
  margin-top: 4px;
}
</style>
