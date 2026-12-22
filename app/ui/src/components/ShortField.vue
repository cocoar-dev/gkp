<script setup lang="ts">
import { CoarTextInput } from '@cocoar/vue-ui';
import { computed } from 'vue';

/** A short text with a fixed form, such as a time. What a person types is read when they leave the field. */
const model = defineModel<string>({ required: true });
const props = defineProps<{ label: string; hint: string; read: (text: string) => string | null; show?: (value: string) => string; optional?: boolean }>();

const invalid = computed(() => (model.value.trim() ? props.read(model.value) === null : !props.optional));
const shown = computed(() => {
  const value = props.read(model.value);
  return value === model.value && props.show ? props.show(value) : model.value;
});

function normalize(): void {
  model.value = props.read(model.value) ?? model.value;
}
</script>

<template>
  <label @focusout="normalize">
    <span class="muted">{{ label }}</span>
    <CoarTextInput :model-value="shown" size="s" :error="invalid" :placeholder="hint" @update:model-value="model = $event" />
  </label>
</template>

<style scoped>
label {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 2px;
  width: 108px;
}
</style>
