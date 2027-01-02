<script setup lang="ts">
import type { Finding } from '../api/contracts';
import { useText } from '../i18n';
import StatusText, { type Tone } from './StatusText.vue';

/** What the check found in a delivery. */
defineProps<{ findings: Finding[] }>();

const { t, named, number } = useText();
const tones: Record<Finding['severity'], Tone> = { info: 'neutral', warning: 'warning', blocking: 'error' };
</script>

<template>
  <p v-if="!findings.length" class="muted">{{ t('imports.noFindings') }}</p>
  <ul v-else :aria-label="t('imports.findings')">
    <li v-for="finding in findings" :key="finding.code" class="row">
      <StatusText :tone="tones[finding.severity]">{{ number(finding.count) }} × {{ named('imports.finding', finding.code) }}</StatusText>
      <span v-if="finding.detail" class="muted">{{ finding.detail }}</span>
    </li>
  </ul>
</template>

<style scoped>
.row {
  gap: 0 var(--coar-spacing-s);
}
</style>
