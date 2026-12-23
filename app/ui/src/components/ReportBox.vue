<script setup lang="ts">
import { CoarButton, CoarFormField, CoarTextInput } from '@cocoar/vue-ui';
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue';
import { api } from '../api/client';
import type { ReportInfo, ReportTopic } from '../api/contracts';
import { useFeedback } from '../feedback';
import { useText } from '../i18n';

/** Takes what somebody noticed about a place. One tap says what is wrong, words are optional where the topic says enough. */
const props = defineProps<{ placeId: string }>();
const emit = defineEmits<{ sent: [report: ReportInfo] }>();

const TOPICS: ReportTopic[] = ['closed', 'opening_hours', 'position', 'other'];

const { t } = useText();
const { fail } = useFeedback();
const step = ref<'offer' | 'ask' | 'sent'>('offer');
const topic = ref<ReportTopic | null>(null);
const text = ref('');
const tried = ref(false);
const sending = ref(false);
const heading = useTemplateRef('heading');
const missing = computed(() => topic.value === 'other' && !text.value.trim());

async function go(next: typeof step.value): Promise<void> {
  step.value = next;
  [topic.value, text.value, tried.value] = [null, '', false];
  await nextTick();
  heading.value?.focus();
}
watch(() => props.placeId, () => (step.value = 'offer'));

async function send(): Promise<void> {
  tried.value = true;
  if (!topic.value || missing.value || sending.value) return;
  sending.value = true;
  try {
    const report = await api.report(props.placeId, { topic: topic.value, text: text.value.trim() || null });
    emit('sent', report);
    await go('sent');
  } catch (error) {
    fail(error);
  } finally {
    sending.value = false;
  }
}
</script>

<template>
  <section :aria-label="t('reports.offer')">
    <div v-if="step !== 'ask'" class="line">
      <h2 ref="heading" tabindex="-1" :role="step === 'sent' ? 'status' : undefined">{{ t(step === 'sent' ? 'reports.thanks' : 'reports.offer') }}</h2>
      <p v-if="step === 'offer'" class="hint">{{ t('reports.offerText') }}</p>
      <CoarButton :variant="step === 'sent' ? 'ghost' : 'secondary'" size="s" :icon-start="step === 'sent' ? undefined : 'flag'" @click="go('ask')">{{ t(step === 'sent' ? 'reports.another' : 'reports.action') }}</CoarButton>
    </div>
    <form v-else class="stack" novalidate @submit.prevent="send">
      <h2 ref="heading" tabindex="-1">{{ t('reports.question') }}</h2>
      <div class="row" role="group" :aria-label="t('reports.question')">
        <CoarButton v-for="each in TOPICS" :key="each" type="button" size="s" :variant="topic === each ? 'primary' : 'secondary'" :aria-pressed="topic === each" @click="topic = each">{{ t(`reports.topic.${each}`) }}</CoarButton>
      </div>
      <template v-if="topic">
        <CoarFormField :label="t(topic === 'other' ? 'reports.describe' : 'reports.seen')" :error="tried && missing ? t('form.problem.required') : undefined" :required="topic === 'other'">
          <CoarTextInput v-model="text" :rows="3" :maxlength="1000" />
        </CoarFormField>
        <div class="row">
          <CoarButton type="submit" size="s" :loading="sending">{{ t('reports.send') }}</CoarButton>
          <CoarButton type="button" variant="ghost" size="s" @click="go('offer')">{{ t('action.cancel') }}</CoarButton>
        </div>
      </template>
    </form>
  </section>
</template>

<style scoped>
.line {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px 10px;
}

.line > :last-child {
  margin-left: auto;
}

.hint {
  color: var(--coar-text-neutral-secondary);
}
</style>
