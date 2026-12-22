import { ref } from 'vue';
import { api } from './api/client';

/** Shown in the navigation of every page. */
export const openReviews = ref(0);

export async function refreshOpenReviews(): Promise<void> {
  try {
    openReviews.value = (await api.reviews()).open;
  } catch {
    // The page itself reports a failure. A missing number in the navigation is no reason to interrupt.
  }
}
