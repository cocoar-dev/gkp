import type { RegionState, SourceState } from '../api/contracts';

/** Whether a state is good, bad or neither, as `StatusText` shows it. */
export const regionStatusTone: Record<RegionState | SourceState, 'neutral' | 'success' | 'warning' | 'error'> = {
  available: 'neutral',
  imported: 'neutral',
  current: 'success',
  waiting: 'neutral',
  running: 'neutral',
  publishing: 'neutral',
  attention: 'warning',
  review: 'warning',
  failed: 'error',
};
