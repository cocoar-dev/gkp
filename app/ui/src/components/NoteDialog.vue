<script setup lang="ts">
import { CoarButton, CoarDialogFooter, CoarFormField, CoarTextInput } from '@cocoar/vue-ui';
import { ref } from 'vue';
import { useText } from '../i18n';

/** Asks before a change of the state of something, and why. Closes with the note, which may be empty. */
defineProps<{ text: string; action: string; label?: string; danger?: boolean; close: (note?: string) => void }>();
const { t } = useText();
const note = ref('');
</script>

<template>
  <div class="stack">
    <p>{{ text }}</p>
    <CoarFormField :label="label ?? t('change.note')">
      <CoarTextInput v-model="note" :rows="2" />
    </CoarFormField>
    <CoarDialogFooter>
      <CoarButton variant="secondary" @click="close()">{{ t('action.cancel') }}</CoarButton>
      <CoarButton :variant="danger ? 'danger' : 'primary'" @click="close(note.trim())">{{ action }}</CoarButton>
    </CoarDialogFooter>
  </div>
</template>
