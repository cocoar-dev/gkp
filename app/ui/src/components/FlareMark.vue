<script setup lang="ts">
/** The sign of a light on a sea chart: a dot, and the flare that says "here". The mark of the app and of the chosen place. */
withDefaults(defineProps<{ size?: number }>(), { size: 28 });
</script>

<template>
  <svg :width="size" :height="size" viewBox="0 0 32 32" aria-hidden="true">
    <path class="flame" d="M10.5 21.5C11 13.5 16.6 4.2 24.6 3.6c3.6-.2 5 2.9 3.6 6.2C25.2 16.4 17 20.6 10.5 21.5Z" />
    <circle class="dot" cx="9" cy="23" r="4.6" />
  </svg>
</template>

<style scoped>
svg {
  display: block;
  flex: none;
}

.flame {
  fill: var(--chart-flare);
}

.dot {
  fill: var(--chart-ink);
}
</style>
