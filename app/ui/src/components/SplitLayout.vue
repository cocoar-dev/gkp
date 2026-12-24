<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import { useText } from '../i18n';

/**
 * A panel next to the map. The panel scrolls, the map stays. Where there is no room for both, the map goes on top, or with
 * `flip` the user changes between them.
 */
defineProps<{ wide?: boolean; flip?: boolean }>();
const mapShown = defineModel<boolean>('mapShown', { default: false });

const { t } = useText();
</script>

<template>
  <div class="split" :class="{ wide, flip, 'map-shown': mapShown }">
    <div class="side"><slot /></div>
    <div class="map"><slot name="map" /></div>
    <div v-if="flip" class="turn">
      <CoarButton :icon-start="mapShown ? 'list' : 'map'" @click="mapShown = !mapShown">{{ t(mapShown ? 'search.showList' : 'search.showMap') }}</CoarButton>
    </div>
  </div>
</template>

<style scoped>
.split {
  position: relative;
  display: grid;
  grid-template: minmax(0, 1fr) / clamp(360px, 36vw, 480px) minmax(0, 1fr);
  height: 100%;
}

.split.wide {
  grid-template-columns: clamp(440px, 46vw, 680px) minmax(0, 1fr);
}

.side {
  /* Keeps the texts that only screen readers get inside of what scrolls. */
  position: relative;
  min-width: 0;
  overflow: auto;
  background: var(--coar-background-neutral-primary);
  border-right: 1px solid var(--coar-border-neutral-tertiary);
}

.map {
  min-width: 0;
}

.turn {
  display: none;
}

@media (max-width: 900px) {
  .split:not(.flip) {
    grid-template: 38% minmax(0, 1fr) / minmax(0, 1fr);
  }

  .split:not(.flip) > .side {
    grid-row: 2;
    border: 0;
  }

  .split:not(.flip) > .map {
    grid-row: 1;
  }
}

@media (max-width: 760px) {
  .flip {
    grid-template-columns: minmax(0, 1fr);
  }

  .flip > .side,
  .flip > .map {
    grid-area: 1 / 1;
    border: 0;
  }

  /* Both keep their size, so that the map can go to the places before anybody looks at it. */
  .flip:not(.map-shown) > .map,
  .flip.map-shown > .side {
    visibility: hidden;
  }

  .turn {
    position: absolute;
    z-index: 3;
    bottom: 16px;
    left: 50%;
    display: block;
    border-radius: var(--coar-button-radius);
    box-shadow: var(--coar-shadow-l);
    transform: translateX(-50%);
  }
}
</style>
