<script setup lang="ts">
import type { Image } from '../api/contracts';
import { webLink } from '../domain/attributes';

/** Who made a picture and under which license: what everybody has to say who shows it. */
defineProps<{ image: Image }>();
</script>

<template>
  <span class="credit">
    <template v-if="image.author">{{ image.author }} · </template>
    <a v-if="webLink(image.licenseUrl)" :href="webLink(image.licenseUrl)!" target="_blank" rel="noopener noreferrer">{{ image.license }}</a>
    <template v-else>{{ image.license }}</template>
    · <a :href="webLink(image.page) ?? undefined" target="_blank" rel="noopener noreferrer">Wikimedia Commons</a>
  </span>
</template>

<style scoped>
.credit {
  overflow-wrap: anywhere;
}
</style>
