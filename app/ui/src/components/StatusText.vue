<script lang="ts">
export type Tone = 'neutral' | 'success' | 'warning' | 'error';
</script>

<script setup lang="ts">
/** A state in words. The sign in front of it says the same as the colour; what is neither good nor bad needs none. */
withDefaults(defineProps<{ tone?: Tone }>(), { tone: 'neutral' });

const signs: Record<Tone, string> = { neutral: '', success: '✓', warning: '!', error: '✕' };
</script>

<template>
  <span class="status" :class="tone"><template v-if="signs[tone]"><span class="sign" aria-hidden="true">{{ signs[tone] }}</span>{{ ' ' }}</template><slot /></span>
</template>

<style scoped>
.status {
  color: var(--coar-text-neutral-secondary);
  font-size: var(--coar-ui-font-size);
}

.sign {
  font-weight: 700;
}

/* A title that tells a state keeps its size. */
h2 > .status {
  font-size: inherit;
}

.success {
  color: var(--coar-text-semantic-success-bold);
}

.warning {
  color: var(--coar-text-semantic-warning-bold);
}

.error {
  color: var(--coar-text-semantic-error-bold);
}
</style>
