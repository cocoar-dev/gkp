<script setup lang="ts">
import { ref, watch } from 'vue';
import type { Image } from '../api/contracts';
import { useText } from '../i18n';
import ImageCredit from './ImageCredit.vue';

const props = defineProps<{ image: Image; name: string }>();

const { t } = useText();

/** The picture is not ours: without it the place is still complete. */
const missing = ref(false);
watch(() => props.image.url, () => (missing.value = false));
</script>

<template>
  <figure v-if="!missing">
    <!-- Nobody else needs to know who looks at which place. -->
    <img :src="image.url" :alt="name" referrerpolicy="no-referrer" decoding="async" @error="missing = true" />
    <figcaption class="muted">{{ t('place.photo') }}: <ImageCredit :image="image" /></figcaption>
  </figure>
</template>

<style scoped>
figure {
  display: grid;
  gap: 4px;
  margin: 0;
}

/* The frame has its size before the picture is there. A picture of another shape fills it and loses a part, which the licenses
   of Wikimedia Commons allow. Its page has all of it. */
img {
  width: 100%;
  aspect-ratio: 3 / 2;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-secondary);
  object-fit: cover;
}
</style>
