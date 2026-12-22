<script setup lang="ts">
import { CoarButton, CoarCard } from '@cocoar/vue-ui';
import type { Fact } from '../api/contracts';
import { useText } from '../i18n';
import AttributeValue from './AttributeValue.vue';
import SourceLine from './SourceLine.vue';
import StatusText from './StatusText.vue';

/** A source says something else than a person did. Only a person can decide who is right. */
defineProps<{ attribute: string; fact: Fact; editable: boolean; busy: boolean }>();
defineEmits<{ confirm: []; adopt: [] }>();

const { t, named } = useText();
</script>

<template>
  <CoarCard borderless role="region" :aria-label="t('conflict.title', { attribute: named('attribute', attribute) })">
    <h2><StatusText tone="warning">{{ t('conflict.title', { attribute: named('attribute', attribute) }) }}</StatusText></h2>
    <div class="values">
      <div class="value">
        <h3>{{ t('conflict.mine') }}</h3>
        <AttributeValue :attribute="attribute" :value="fact.value" />
        <SourceLine :source="fact.source" />
        <CoarButton v-if="editable" size="s" icon-start="check" :disabled="busy" @click="$emit('confirm')">{{ t('conflict.confirm') }}</CoarButton>
      </div>
      <div v-for="(alternative, i) in fact.alternatives" :key="i" class="value">
        <h3>{{ alternative.source.name }}</h3>
        <AttributeValue :attribute="attribute" :value="alternative.value" />
        <SourceLine :source="alternative.source" />
        <!-- Without the own value the order of the sources decides, and the first alternative is the first source. -->
        <CoarButton v-if="editable && i === 0" size="s" variant="tertiary" icon-start="download" :disabled="busy" @click="$emit('adopt')">{{ t('conflict.adopt') }}</CoarButton>
      </div>
    </div>
  </CoarCard>
</template>

<style scoped>
/* As many values side by side as there is room for. */
.values {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 200px), 1fr));
  gap: 16px 24px;
  margin-top: 12px;
}

.value {
  display: grid;
  grid-template-rows: auto auto 1fr auto;
  gap: 6px;
  align-content: start;
  justify-items: start;
}
</style>
