<script setup lang="ts">
import { CoarButton, CoarCodeBlock, CoarIcon, CoarSegmentedControl, CoarTag } from '@cocoar/vue-ui';
import { computed, ref } from 'vue';
import { useText } from '../i18n';
import { session } from '../session';

/** Tells how an assistant gets to the catalog. */
const { t } = useText();
/** The service knows its address when it is configured for agents. Otherwise it is next to this page. */
const address = computed(() => session.me?.agentAddress ?? `${location.origin}/mcp`);

const program = ref<'code' | 'claude' | 'others'>('code');
const programs = computed(() => [
  { value: 'code' as const, label: 'Claude Code' },
  { value: 'claude' as const, label: 'Claude' },
  { value: 'others' as const, label: t('connect.others') },
]);
const step = computed(
  () =>
    ({
      code: { language: 'bash', code: `claude mcp add --transport http gkp ${address.value}` },
      claude: { language: 'text', code: address.value },
      others: { language: 'json', code: JSON.stringify({ mcpServers: { gkp: { type: 'http', url: address.value } } }, null, 2) },
    })[program.value],
);
const TOOLS = ['search', 'place', 'hours', 'categories', 'coverage'] as const;

const copied = ref(false);
async function copy(): Promise<void> {
  try {
    await navigator.clipboard.writeText(address.value);
    copied.value = true;
    setTimeout(() => (copied.value = false), 1800);
  } catch {
    // The address next to the button can be selected.
  }
}

/** The name of the place in the answer looks as everywhere else. */
const answer = computed(() => t('connect.answer', { place: '\n' }).split('\n'));
</script>

<template>
  <div class="page">
    <div class="top">
      <div>
        <h1>{{ t('connect.title') }}</h1>
        <p class="lead">{{ t('connect.text') }}</p>
        <div class="address" role="group" :aria-label="t('connect.address')">
          <code>{{ address }}</code>
          <CoarButton :icon-start="copied ? 'check' : 'copy'" @click="copy">{{ t(copied ? 'connect.copied' : 'connect.copy') }}</CoarButton>
        </div>
      </div>
      <figure class="talk" :aria-label="t('connect.example')">
        <p class="ask">{{ t('connect.question') }}</p>
        <p class="call"><CoarIcon name="search" size="s" />{{ t('connect.call') }}</p>
        <div class="answer">
          <p>{{ answer[0] }}<span class="place-name">{{ t('connect.answerPlace') }}</span>{{ answer[1] }}</p>
          <p>{{ t('connect.answerUnknown') }}</p>
        </div>
      </figure>
    </div>

    <div class="below">
      <section class="sheet">
        <div class="head">
          <h2 class="section">{{ t('connect.setup') }}</h2>
          <CoarSegmentedControl v-model="program" size="s" :options="programs" :aria-label="t('connect.program')" />
        </div>
        <p>{{ t(`connect.steps.${program}`) }}</p>
        <CoarCodeBlock :code="step.code" :language="step.language" :collapsible="false" />
        <p class="quiet">{{ t('connect.password') }}</p>
      </section>
      <section>
        <h2 class="section">{{ t('connect.tools') }}</h2>
        <ul>
          <li v-for="tool in TOOLS" :key="tool">
            <strong>{{ t(`connect.tool.${tool}.name`) }}</strong>
            <span class="quiet">{{ t(`connect.tool.${tool}.text`) }}</span>
          </li>
        </ul>
        <p class="row"><CoarTag variant="neutral">{{ t('connect.readOnly') }}</CoarTag><span class="quiet">{{ t('connect.readOnlyText') }}</span></p>
      </section>
    </div>
  </div>
</template>

<style scoped>
.page {
  padding-block: 40px 72px;
}

.top,
.below {
  display: grid;
  grid-template-columns: minmax(0, 1.1fr) minmax(0, 1fr);
  gap: 56px;
}

.below {
  align-items: start;
}

.top {
  align-items: center;
  margin-bottom: 48px;
}

h1 {
  font-size: var(--title-page);
}

.lead {
  max-width: 44ch;
  margin: 16px 0 24px;
  font-size: 19px;
  line-height: 1.45;
}

.address {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 8px 8px 8px 18px;
  border: 1px solid var(--coar-border-neutral-secondary);
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
}

code {
  font: 15px/1.5 ui-monospace, SFMono-Regular, Menlo, monospace;
  overflow-wrap: anywhere;
}

.talk {
  display: grid;
  gap: 12px;
  margin: 0;
}

.ask {
  justify-self: end;
  max-width: 84%;
  padding: 14px 18px;
  border-radius: var(--coar-card-radius);
  background: var(--chart-ink);
  color: var(--chart-paper);
}

.call {
  display: flex;
  align-items: center;
  gap: 8px;
  color: var(--coar-text-neutral-secondary);
  font-size: 14px;
}

.answer {
  display: grid;
  gap: 10px;
  max-width: 92%;
  padding: 16px 20px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
}

.answer .place-name {
  color: var(--coar-text-accent-primary);
  font-size: 18px;
}

.sheet {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  align-content: start;
  gap: 14px;
  padding: 26px 28px;
  border-radius: var(--coar-card-radius);
  background: var(--coar-background-neutral-primary);
}

.head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.quiet {
  color: var(--coar-text-neutral-secondary);
}

ul {
  margin: 14px 0;
}

li {
  display: grid;
  padding: 11px 0;
  border-top: 1px solid var(--coar-border-neutral-secondary);
}

@media (max-width: 900px) {
  .top,
  .below {
    grid-template-columns: minmax(0, 1fr);
    gap: 36px;
  }
}

@media (max-width: 700px) {
  .page {
    padding-block: 24px;
  }

  .address {
    flex-direction: column;
    align-items: stretch;
    padding: 14px;
  }

  .sheet {
    padding: 18px 16px;
  }
}
</style>
