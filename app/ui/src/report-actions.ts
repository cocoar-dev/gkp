import { useDialog } from '@cocoar/vue-ui';
import { ref } from 'vue';
import { api } from './api/client';
import type { ReportInfo } from './api/contracts';
import NoteDialog from './components/NoteDialog.vue';
import { useFeedback } from './feedback';
import { useText } from './i18n';
import { refreshOpenReports } from './open-reports';
import { forgetResults } from './search-session';

/** What an editor does with a report. `changed` runs after every attempt: a failed one may mean that somebody else was faster. */
export function useReportActions(changed: () => Promise<unknown>) {
  const dialog = useDialog();
  const { t, date } = useText();
  const { done, fail } = useFeedback();
  const busy = ref(false);

  async function run(step: () => Promise<unknown>, message: string, undo?: () => void): Promise<void> {
    if (busy.value) return;
    busy.value = true;
    try {
      await step();
      done(message, undo && { label: t('action.undo'), callback: undo });
    } catch (reason) {
      fail(reason);
    } finally {
      await Promise.all([changed(), refreshOpenReports()]);
      busy.value = false;
    }
  }

  const reopen = (report: ReportInfo) => run(() => api.decideReport(report.id, { status: 'open' }), t('reports.reopened'));

  const settle = (report: ReportInfo) =>
    run(() => api.decideReport(report.id, { status: 'done' }), t('reports.settled'), () => void reopen(report));

  async function decline(report: ReportInfo): Promise<void> {
    const note = await dialog.open<string>(NoteDialog, { title: t('reports.decline'), size: 's' }, { text: t('reports.declineText'), label: t('reports.answer'), action: t('reports.decline') }).result;
    if (note !== undefined) await run(() => api.decideReport(report.id, { status: 'declined', note: note || null }), t('reports.declined'), () => void reopen(report));
  }

  /** One change of the place that settles the report as well. */
  async function close(report: ReportInfo): Promise<void> {
    const note = await dialog.open<string>(NoteDialog, { title: t('change.close'), size: 's' }, { text: t('change.closeText'), action: t('action.confirm') }).result;
    if (note === undefined) return;
    await run(async () => {
      const { place } = await api.place(report.place.id);
      await api.edit(place!.id, {
        expectedRevision: place!.revision,
        entries: [{ attribute: 'operating_status', value: 'permanently_closed', origin: { note: t('reports.origin', { date: date(report.reportedAt) }) } }],
        note: note || null,
        report: report.id,
      });
      forgetResults();
    }, t('reports.adopted'));
  }

  return { busy, reopen, settle, decline, close };
}
