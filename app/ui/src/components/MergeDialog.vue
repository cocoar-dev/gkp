<script setup lang="ts">
import { CoarButton, CoarDialogFooter, CoarFormField, CoarNotice, CoarTextInput } from '@cocoar/vue-ui';
import { onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api/client';
import type { PlaceProfile, PlaceSummary } from '../api/contracts';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';
import { useLoad } from '../load';
import PlaceRow from './PlaceRow.vue';

const props = defineProps<{ place: PlaceProfile; close: (result?: { into: PlaceSummary; note: string }) => void }>();

const { t } = useText();
const { describe } = useFeedback();
const text = ref('');
const note = ref('');
const chosen = ref<PlaceSummary | null>(null);

// A duplicate usually lies nearby, so that is what the list starts with.
const { data, error, reload } = useLoad(async () => {
  const { lat, lon } = props.place.position;
  const d = 0.002;
  const answer = await api.search({
    q: text.value.trim(),
    lat,
    lon,
    bbox: text.value.trim() ? undefined : [lon - d * 1.5, lat - d, lon + d * 1.5, lat + d].join(','),
    includeClosed: true,
    limit: 8,
  });
  return answer.items.filter((p) => p.id !== props.place.id).sort((a, b) => (text.value.trim() ? 0 : (a.metres ?? 0) - (b.metres ?? 0)));
});
let typing: ReturnType<typeof setTimeout> | undefined;
watch(text, () => {
  chosen.value = null;
  clearTimeout(typing);
  typing = setTimeout(reload, 250);
});
onBeforeUnmount(() => clearTimeout(typing));
void reload();
</script>

<template>
  <div class="stack">
    <p>{{ t('change.mergeText', { name: place.name }) }}</p>
    <CoarFormField :label="t('change.mergeSearch')">
      <CoarTextInput v-model="text" :placeholder="t('search.placeholder')" clearable />
    </CoarFormField>
    <CoarNotice v-if="error" variant="error">{{ describe(error) }}</CoarNotice>
    <fieldset v-else-if="data?.length">
      <legend>{{ text.trim() ? t('search.list') : t('change.mergeNearby') }}</legend>
      <!-- Plain radio buttons: the ones of the library do not let their text fill a row. -->
      <div class="rows">
        <label v-for="candidate in data" :key="candidate.id" :class="{ chosen: chosen?.id === candidate.id }">
          <input v-model="chosen" type="radio" name="into" :value="candidate" />
          <PlaceRow :place="candidate" />
        </label>
      </div>
    </fieldset>
    <p v-else-if="data" class="muted">{{ t('coar.ui.select.noResults') }}</p>
    <CoarFormField :label="t('change.note')">
      <CoarTextInput v-model="note" />
    </CoarFormField>
    <CoarDialogFooter>
      <CoarButton variant="secondary" @click="close()">{{ t('action.cancel') }}</CoarButton>
      <CoarButton :disabled="!chosen" @click="chosen && close({ into: chosen, note: note.trim() })">{{ t('change.mergeAction') }}</CoarButton>
    </CoarDialogFooter>
  </div>
</template>

<style scoped>
fieldset {
  max-height: 300px;
  margin: 0;
  overflow: auto;
  padding: 0;
  border: 0;
}

legend {
  margin-bottom: 6px;
  padding: 0;
  font-weight: 600;
}

label {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  align-items: center;
  padding-left: 12px;
  cursor: pointer;
}

label:hover {
  background: var(--coar-background-neutral-tertiary);
}

.chosen,
.chosen:hover {
  background: var(--coar-background-accent-tertiary);
}

/* Inside of the row: the scroll area would cut a ring around it. */
label:has(:focus-visible) {
  outline: var(--coar-focus-width) solid var(--coar-focus-color);
  outline-offset: calc(var(--coar-focus-width) * -1);
}

input {
  width: 18px;
  height: 18px;
  margin: 0;
  outline: none;
  accent-color: var(--coar-background-accent-primary);
}
</style>
