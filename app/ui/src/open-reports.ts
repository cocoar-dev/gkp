import { ref } from 'vue';
import { api } from './api/client';

/** Shown in the navigation of every page: somebody waits for an answer to each of them. */
export const openReports = ref(0);

export async function refreshOpenReports(): Promise<void> {
  try {
    openReports.value = (await api.reports({ limit: 1 })).open;
  } catch {
    // The page itself reports a failure. A missing number in the navigation is no reason to interrupt.
  }
}
