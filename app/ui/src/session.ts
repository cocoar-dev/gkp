import { reactive } from 'vue';
import { ApiError, api } from './api/client';
import type { CategoryGroupInfo, CategoryInfo, MeAnswer, Permission, ReferenceAnswer } from './api/contracts';

interface Session {
  state: 'loading' | 'signed_out' | 'failed' | 'ready';
  error: unknown;
  me: MeAnswer | null;
  reference: ReferenceAnswer;
}

export const session = reactive<Session>({
  state: 'loading',
  error: null,
  me: null,
  reference: { groups: [], categories: [], features: [], sources: [], attributes: [], coverage: [] },
});

export async function loadSession(): Promise<void> {
  try {
    session.me = await api.me();
    if (may('read')) session.reference = await api.reference();
    session.state = 'ready';
  } catch (error) {
    session.error = error;
    session.state = error instanceof ApiError && error.status === 401 ? 'signed_out' : 'failed';
  }
}

export function may(permission: Permission): boolean {
  const mine = session.me?.permissions ?? [];
  // `edit` and `publish` include `read`.
  return permission === 'read' ? mine.length > 0 : mine.includes(permission);
}

export function signIn(): void {
  const here = location.pathname + location.search;
  location.assign(`/auth/sign-in?returnUrl=${encodeURIComponent(here)}`);
}

export function categoryOf(key: string): { category?: CategoryInfo; group?: CategoryGroupInfo } {
  const category = session.reference.categories.find((c) => c.key === key);
  return { category, group: session.reference.groups.find((g) => g.key === category?.group) };
}
