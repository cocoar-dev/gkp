<script setup lang="ts">
import { ref, watch } from 'vue';
import type { Image } from '../api/contracts';
import ImageCredit from './ImageCredit.vue';

const props = defineProps<{ image: Image; name: string }>();

/** The picture is not ours: without it the place is still complete. */
const missing = ref(false);
watch(() => props.image.url, () => (missing.value = false));
</script>

<template>
  <figure v-if="!missing">
    <!-- Nobody else needs to know who looks at which place. -->
    <img :src="image.url" :alt="name" referrerpolicy="no-referrer" decoding="async" @error="missing = true" />
    <figcaption class="muted"><ImageCredit :image="image" /></figcaption>
  </figure>
</template>

<style scoped>
figure {
  display: grid;
  gap: 4px;
  margin: 0;
}

/* The frame has its size before the picture is there, and shows all of it: the license may not allow to crop it. */
img {
  width: 100%;
  height: 220px;
  border-radius: var(--coar-radius-m, 8px);
  background: var(--coar-background-neutral-secondary);
  object-fit: contain;
}
</style>
