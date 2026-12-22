<script setup lang="ts">
/** A panel next to the map. Where there is no room for both, the map goes on top. */
defineProps<{ wide?: boolean }>();
</script>

<template>
  <div class="split" :class="{ wide }">
    <div class="side"><slot /></div>
    <div class="map"><slot name="map" /></div>
  </div>
</template>

<style scoped>
.split {
  display: grid;
  grid-template-columns: clamp(340px, 34vw, 440px) minmax(0, 1fr);
  height: 100%;
}

.split.wide {
  grid-template-columns: clamp(440px, 46vw, 680px) minmax(0, 1fr);
}

.side {
  min-width: 0;
  overflow: auto;
  border-right: 1px solid var(--coar-border-neutral-tertiary);
}

.map {
  min-width: 0;
}

@media (max-width: 900px) {
  .split,
  .split.wide {
    grid-template: 38% minmax(0, 1fr) / minmax(0, 1fr);
  }

  .side {
    grid-row: 2;
    border: 0;
    border-top: 1px solid var(--coar-border-neutral-tertiary);
  }

  .map {
    grid-row: 1;
  }
}
</style>
