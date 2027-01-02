<script setup lang="ts">
/** The buttons in the corner of a map. */
import { CoarButton } from '@cocoar/vue-ui';
import { useText } from '../i18n';

const emit = defineEmits<{ zoom: [by: 1 | -1] }>();
const { t } = useText();
</script>

<template>
  <div class="zoom">
    <CoarButton variant="secondary" size="s" icon-start="plus" :aria-label="t('map.zoomIn')" @click="emit('zoom', 1)" />
    <CoarButton variant="secondary" size="s" icon-start="minus" :aria-label="t('map.zoomOut')" @click="emit('zoom', -1)" />
  </div>
</template>

<style scoped>
.zoom {
  position: absolute;
  z-index: 2;
  right: 12px;
  bottom: 32px;
  display: grid;
  gap: 6px;
}

.zoom > * {
  --coar-background-neutral-secondary: var(--coar-background-neutral-primary);
  filter: drop-shadow(0 1px 3px rgb(27 42 74 / 25%));
}
</style>
