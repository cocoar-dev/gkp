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
/** Where it is and how to reach it comes first. */
const FIRST = ['address', 'phone', 'website', 'email'];
/** What the page shows above. Only who keeps the data needs it again, with its source. */
const ABOVE = ['name', 'category', 'features', 'operating_status', 'short_description', 'image', 'position'];
const known = computed(() => {
  const all = inOrder(Object.keys(props.place.facts)).filter((a) => props.editable || !ABOVE.includes(a));
  return [...FIRST.filter((a) => all.includes(a)), ...all.filter((a) => !FIRST.includes(a))];
});
/** Most places have no other name and no feature, and nobody misses them. */
const RARE = ['aliases', 'features'];
const unknown = computed(() => ATTRIBUTES.filter((a) => !RARE.includes(a) && !(a in props.place.facts)).map((a) => t(`attribute.${a}`)));
</script>

<template>
  <section>
    <h2 class="section">{{ t('place.facts') }}</h2>
    <dl>
      <div v-for="attribute in known" :key="attribute" class="fact">
        <dt>{{ named('attribute', attribute) }}</dt>
        <dd>
          <AttributeValue :attribute="attribute" :value="place.facts[attribute]!.value" />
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
        <dd class="source"><SourceLine :source="place.facts[attribute]!.source" /></dd>
      </div>
    </dl>
    <p v-if="unknown.length" class="muted">{{ t('place.unknown', { names: unknown.join(', ') }) }}</p>
  </section>
</template>

<style scoped>
dl {
  margin-top: 10px;
}

.fact {
  display: grid;
  grid-template-columns: 8em minmax(0, 1fr) minmax(0, 13em);
  gap: 2px 16px;
  padding: 11px 0;
  border-top: 1px solid var(--coar-border-neutral-tertiary);
}

.fact:first-child {
  border: 0;
}

dt {
  color: var(--coar-text-neutral-secondary);
}

dd {
  display: grid;
  gap: 2px;
  justify-items: start;
}

.source {
  justify-items: end;
  padding-top: 2px;
  text-align: right;
}

.alternative {
  display: grid;
  gap: 4px;
  justify-items: start;
  margin: 8px 0 12px;
}

@media (max-width: 1100px) {
  .fact {
    grid-template-columns: 8em minmax(0, 1fr);
  }

  .source {
    grid-column: 2;
    justify-items: start;
    text-align: left;
  }
}

@media (max-width: 420px) {
  .fact {
    grid-template-columns: minmax(0, 1fr);
  }

  .source {
    grid-column: 1;
  }
}
</style>
