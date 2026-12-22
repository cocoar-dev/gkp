<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import type { Fact } from '../api/contracts';
import { useText } from '../i18n';
import AttributeValue from './AttributeValue.vue';
import SourceLine from './SourceLine.vue';

/** A source says something else than a person did. Only a person can decide who is right. */
defineProps<{ attribute: string; fact: Fact; editable: boolean; busy: boolean }>();
defineEmits<{ confirm: []; adopt: [] }>();

const { t, named } = useText();
</script>

<template>
  <section class="conflict" :aria-label="t('conflict.title', { attribute: named('attribute', attribute) })">
    <h2>{{ t('conflict.title', { attribute: named('attribute', attribute) }) }}</h2>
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
        <CoarButton v-if="editable && i === 0" size="s" variant="secondary" icon-start="download" :disabled="busy" @click="$emit('adopt')">{{ t('conflict.adopt') }}</CoarButton>
      </div>
    </div>
  </section>
</template>

<style scoped>
.conflict {
  display: grid;
  gap: 12px;
  padding: 16px;
  border: 1px solid var(--coar-border-semantic-warning-subtle);
  border-radius: var(--coar-panel-radius);
  background: var(--coar-background-semantic-warning-subtlest);
  container-type: inline-size;
}

.values {
  display: grid;
  gap: 8px;
}

@container (min-width: 460px) {
  .values {
    grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  }
}

.value {
  display: grid;
  grid-template-rows: auto 1fr auto;
  gap: 6px;
  align-content: start;
  justify-items: start;
  padding: 12px;
  border-radius: var(--coar-control-radius);
  background: var(--coar-background-neutral-primary);
}

h3 {
  color: var(--coar-text-neutral-secondary);
}
</style>
