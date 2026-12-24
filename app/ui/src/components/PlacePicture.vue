<script setup lang="ts">
import { CoarIcon } from '@cocoar/vue-ui';
import { ref, watch } from 'vue';
import type { Image } from '../api/contracts';
import { categorySign } from '../icons';

/** A picture in a list, cut to its frame. Without one the sign of the category takes its place. */
const props = defineProps<{ image?: Image | null; category: string; large?: boolean }>();

const missing = ref(false);
watch(() => props.image?.url, () => (missing.value = false));
</script>

<template>
  <span class="picture">
    <!-- Nobody else needs to know who looks at which place. The name of the place is next to it. -->
    <img v-if="image && !missing" :src="large ? image.url : (image.smallUrl ?? image.url)" alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer" @error="missing = true" />
    <CoarIcon v-else :name="categorySign(category)" size="l" />
  </span>
</template>

<style scoped>
.picture {
  display: grid;
  place-items: center;
  overflow: hidden;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-secondary);
  color: var(--coar-text-neutral-tertiary);
}

img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
}
</style>
