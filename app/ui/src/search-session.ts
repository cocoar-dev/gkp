import { computed, reactive, shallowRef } from 'vue';
import { api } from './api/client';
import type { SearchAnswer } from './api/contracts';
import { type SearchState, toQuery } from './domain/search';
import { wayBack } from './way-back';

const LIMIT = 100;

/** The current search. It outlives the pages, so that going back from a place shows the same results. */
export const results = reactive({
  answer: null as SearchAnswer | null,
  error: null as unknown,
  loading: false,
  highlighted: null as string | null,
});
/** The question `results` answers. Null before the first one. */
const asked = shallowRef<string | null>(null);
let running: AbortController | undefined;

export const places = computed(() => results.answer?.items ?? []);

/** The place somebody opened from the results. */
export const resultsBack = wayBack();

/** Without an area the results near `center` come first. Returns whether there is a new answer. */
export async function search(state: SearchState, center: { lat: number; lon: number } | null, again = false): Promise<boolean> {
  const question = JSON.stringify(toQuery(state));
  if (question === asked.value && !again) return false;
  asked.value = question;
  running?.abort();
  const mine = (running = new AbortController());
  results.loading = true;
  try {
    results.answer = await api.search(
      {
        q: state.q.trim(),
        category: state.categories.join(','),
        feature: state.features.join(','),
        bbox: state.area?.join(','),
        ...(state.area ? {} : center),
        includeClosed: state.includeClosed,
        limit: LIMIT,
      },
      mine.signal,
    );
    results.error = null;
    results.loading = false;
    return true;
  } catch (error) {
    if (mine.signal.aborted) return false;
    results.error = error;
    results.answer = null;
    results.loading = false;
    return false;
  }
}

/** After a change of a place the results may be wrong. The next search asks again. */
export function forgetResults(): void {
  asked.value = null;
}
