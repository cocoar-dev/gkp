/** What the activities can be narrowed to, and the kinds of the API that belong to each. */
export const activityTopics = {
  care: ['create', 'edit', 'merge', 'unmerge', 'withdraw', 'reinstate', 'review'],
  reports: ['report', 'report_done', 'report_declined', 'report_open'],
  imports: ['import', 'seal', 'reject', 'region_on', 'region_off', 'region_now', 'schedule_on', 'schedule_off'],
  automatic: ['resolve', 'expire'],
} as const;

export type ActivityTopic = keyof typeof activityTopics;

export const isActivityTopic = (name: unknown): name is ActivityTopic => typeof name === 'string' && Object.hasOwn(activityTopics, name);

const signs: Record<string, string> = {
  create: 'plus', edit: 'pencil', merge: 'combine', unmerge: 'split', withdraw: 'eye-off', reinstate: 'eye', review: 'list-checks',
  report: 'flag', report_done: 'check', report_declined: 'x', report_open: 'flag',
  import: 'database', seal: 'clipboard-check', reject: 'x-circle', region_on: 'map', region_off: 'map', region_now: 'refresh-cw', schedule_on: 'calendar-clock', schedule_off: 'calendar-clock',
  resolve: 'refresh-cw', expire: 'clock',
};

export const activitySign = (kind: string): string => signs[kind] ?? 'activity';
