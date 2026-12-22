<script setup lang="ts">
import { CoarButton } from '@cocoar/vue-ui';
import { computed } from 'vue';
import type { FactAlternative, PlaceProfile } from '../api/contracts';
import { ATTRIBUTES, inOrder } from '../domain/attributes';
import { useText } from '../i18n';
import AttributeValue from './AttributeValue.vue';
import SourceLine from './SourceLine.vue';

const props = defineProps<{ place: PlaceProfile; editable: boolean; busy: boolean }>();
defineEmits<{ fix: [attribute: string, alternative: FactAlternative] }>();

const { t, named } = useText();
const known = computed(() => inOrder(Object.keys(props.place.facts)));
const unknown = computed(() => ATTRIBUTES.filter((a) => a !== 'aliases' && !(a in props.place.facts)).map((a) => t(`attribute.${a}`)));
</script>

<template>
  <section class="panel stack">
    <h2>{{ t('place.facts') }}</h2>
    <dl>
      <div v-for="attribute in known" :key="attribute" class="fact">
        <dt>{{ named('attribute', attribute) }}</dt>
        <dd>
          <AttributeValue :attribute="attribute" :value="place.facts[attribute]!.value" />
          <SourceLine :source="place.facts[attribute]!.source" />
          <!-- Conflicts have a card of their own above. -->
          <details v-if="place.facts[attribute]!.state === 'known' && place.facts[attribute]!.alternatives.length">
            <summary class="muted">{{ t('place.alternatives') }}</summary>
            <div v-for="(alternative, i) in place.facts[attribute]!.alternatives" :key="i" class="alternative">
              <AttributeValue :attribute="attribute" :value="alternative.value" />
              <SourceLine :source="alternative.source" />
              <CoarButton v-if="editable" size="xs" variant="secondary" :disabled="busy" @click="$emit('fix', attribute, alternative)">{{ t('place.fixAlternative') }}</CoarButton>
            </div>
          </details>
        </dd>
      </div>
    </dl>
    <p v-if="unknown.length" class="muted">{{ t('place.unknown', { names: unknown.join(', ') }) }}</p>
  </section>
</template>

<style scoped>
.stack {
  gap: 8px;
}

.fact {
  display: grid;
  grid-template-columns: 8em minmax(0, 1fr);
  gap: 12px;
  padding: 10px 0;
  border-bottom: 1px solid var(--coar-border-neutral-quaternary);
}

dt {
  color: var(--coar-text-neutral-secondary);
}

dd {
  display: grid;
  gap: 2px;
  justify-items: start;
}

summary {
  cursor: pointer;
}

.alternative {
  display: grid;
  gap: 4px;
  justify-items: start;
  margin: 8px 0;
  padding-left: 12px;
  border-left: 2px solid var(--coar-border-neutral-tertiary);
}

@media (max-width: 420px) {
  .fact {
    grid-template-columns: minmax(0, 1fr);
    gap: 2px;
  }
}
</style>
