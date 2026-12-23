<script setup lang="ts">
import { computed } from 'vue';
import type { FactSource } from '../api/contracts';
import { webLink } from '../domain/attributes';
import { useText } from '../i18n';

/** Where a value is from. */
const props = defineProps<{ source: FactSource }>();

const { t, day, moment } = useText();
const parts = computed(() => {
  const s = props.source;
  return [
    s.key === 'editorial' ? t('place.editorial') : s.name,
    // Word joiners: the hyphens of a date are no place to break the line.
    s.release && t('place.release', { release: s.release.replaceAll('-', '\u2060-\u2060') }),
    s.note,
    s.observedOn && t('place.observed', { date: day(s.observedOn) }),
    s.pinned && t('place.pinned'),
    s.validUntil && t('place.validUntil', { date: moment(s.validUntil) }),
    s.recordedBy && t('place.by', { name: s.recordedBy }),
  ].filter(Boolean);
});
const link = computed(() => webLink(props.source.url));
</script>

<template>
  <span class="muted">
    {{ parts.join(' · ') }}<template v-if="link"> · <a :href="link" target="_blank" rel="noopener noreferrer">{{ t('place.originLink') }}</a></template>
  </span>
</template>
