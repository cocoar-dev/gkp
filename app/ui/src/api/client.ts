import type * as C from './contracts';

/** An answer of the API that is no success. `code` is one of the codes of the contract or `http_<status>`. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    readonly detail: string | null,
    /** Seconds until it makes sense to try again, when the service says so. */
    readonly retryAfter: number | null = null,
  ) {
    super(detail ?? code);
  }
}

type Query = Record<string, string | number | boolean | null | undefined>;

async function request<T>(method: string, path: string, options: { query?: Query; body?: object; signal?: AbortSignal } = {}): Promise<T> {
  const query = new URLSearchParams();
  for (const [name, value] of Object.entries(options.query ?? {})) {
    if (value !== null && value !== undefined && value !== '') query.set(name, String(value));
  }
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (method !== 'GET') headers['X-GKP-Request'] = '1';
  if (options.body) headers['Content-Type'] = 'application/json';

  let response: Response;
  try {
    response = await fetch(`${path}${query.size ? `?${query}` : ''}`, {
      method,
      headers,
      body: options.body && JSON.stringify(options.body),
      signal: options.signal,
    });
  } catch (error) {
    if (options.signal?.aborted) throw error;
    throw new ApiError(0, 'unreachable', null);
  }
  const text = await response.text();
  let content: unknown = null;
  try {
    content = text ? JSON.parse(text) : null;
  } catch {
    // A proxy in between answers with HTML. The status says enough.
  }
  if (response.ok) return content as T;
  // An identifier nobody knows is an answer, not a failure.
  if (isPlaceAnswer(content)) return content as T;
  const problem = content as { code?: string; detail?: string } | null;
  throw new ApiError(response.status, problem?.code ?? `http_${response.status}`, problem?.detail ?? null, Number(response.headers.get('Retry-After')) || null);
}

function isPlaceAnswer(content: unknown): boolean {
  return typeof content === 'object' && content !== null && 'resolution' in content;
}

let signedInAgain: () => Promise<void> | null = () => null;
/** Sets what a question waits for when nobody is signed in any more. Null when there is nothing to wait for. */
export function whenSignedOut(wait: typeof signedInAgain): void {
  signedInAgain = wait;
}

/** Asks the API. A question that finds nobody signed in was not even looked at, so it can be asked again after that. */
async function ask<T>(...question: Parameters<typeof request>): Promise<T> {
  for (;;) {
    try {
      return await request<T>(...question);
    } catch (error) {
      const again = error instanceof ApiError && error.status === 401 ? signedInAgain() : null;
      if (!again) throw error;
      await again;
    }
  }
}

const get = <T>(path: string, query?: Query, signal?: AbortSignal) => ask<T>('GET', `/api/v1${path}`, { query, signal });
const post = <T>(path: string, body?: object) => ask<T>('POST', `/api/v1${path}`, { body });
const put = <T>(path: string, body?: object) => ask<T>('PUT', `/api/v1${path}`, { body });
const place = (id: string) => `/places/${encodeURIComponent(id)}`;

export interface SearchQuestion {
  q?: string;
  category?: string;
  feature?: string;
  lat?: number;
  lon?: number;
  bbox?: string;
  limit?: number;
  includeClosed?: boolean;
  radius?: number;
  /** `now`, or a moment such as `2026-12-26T18:00` in the time zone of each place. */
  at?: string;
  /** Some of `open`, `closed` and `unknown`, separated by commas. */
  opening?: string;
}

export const api = {
  /** Says at once when nobody is signed in. */
  me: () => request<C.MeAnswer>('GET', '/api/v1/me'),
  reference: () => get<C.ReferenceAnswer>('/reference'),
  overview: () => get<C.OverviewAnswer>('/overview'),
  search: (question: SearchQuestion, signal?: AbortSignal) => get<C.SearchAnswer>('/places', { ...question }, signal),
  place: (id: string) => get<C.PlaceAnswer>(place(id)),
  hours: (id: string, from: string, until: string) => get<C.HoursAnswer>(`${place(id)}/hours`, { from, until, at: 'now' }),
  sources: (id: string) => get<C.PlaceSources>(`${place(id)}/sources`),
  history: (id: string) => get<C.HistoryItem[]>(`${place(id)}/history`),
  create: (body: C.CreatePlace) => post<C.PlaceAnswer>('/places', body),
  similar: (body: C.SimilarQuestion) => post<C.SimilarPlace[]>('/places/similar', body),
  edit: (id: string, body: C.EditPlace) => put<C.PlaceAnswer>(`${place(id)}/entries`, body),
  withdraw: (id: string, body: C.ChangePlaceState) => post<C.PlaceAnswer>(`${place(id)}/withdraw`, body),
  reinstate: (id: string, body: C.ChangePlaceState) => post<C.PlaceAnswer>(`${place(id)}/reinstate`, body),
  unmerge: (id: string, body: C.ChangePlaceState) => post<C.PlaceAnswer>(`${place(id)}/unmerge`, body),
  merge: (id: string, body: C.MergePlace) => post<C.PlaceAnswer>(`${place(id)}/merge`, body),
  quality: () => get<C.QualityAnswer>('/quality'),
  reviews: (kind?: string) => get<C.ReviewList>('/reviews', { kind, limit: 100 }),
  decide: (id: number, body: C.DecideReview) => post<null>(`/reviews/${id}/decide`, body),
  reports: (question: { status?: string; place?: string; limit?: number }) => get<C.ReportList>('/reports', question),
  report: (id: string, body: C.CreateReport) => post<C.ReportInfo>(`${place(id)}/reports`, body),
  decideReport: (id: number, body: C.DecideReport) => post<C.ReportInfo>(`/reports/${id}/decide`, body),
  regions: () => get<C.RegionsAnswer>('/regions'),
  regionShapes: () => get<C.RegionShapes>('/regions/map'),
  chooseRegion: (key: string, on: boolean) => put<C.RegionInfo>(`/regions/${key}`, { on }),
  refreshRegion: (key: string) => post<C.RegionInfo>(`/regions/${key}/refresh`),
  runs: (question: { limit?: number; before?: number; source?: string; region?: string; state?: string }) => get<C.RunsAnswer>('/runs', question),
  schedule: () => get<C.ScheduleAnswer>('/schedule'),
  changeSchedule: (source: string, change: C.ChangeSchedule) => put<C.ScheduleAnswer>(`/schedule/${source}`, change),
  /** Without a region all that are kept up to date. */
  startRun: (source: string, region?: string) => post<C.ScheduleAnswer>('/runs', { source, region }),
  intake: () => get<C.IntakeInfo[]>('/intake'),
  seal: (id: number) => post<C.BatchInfo>(`/intake/${id}/seal`),
  batches: () => get<C.BatchInfo[]>('/batches'),
  batch: (id: number) => get<C.BatchInfo>(`/batches/${id}`),
  publish: (id: number, force: boolean) => post<C.BatchInfo>(`/batches/${id}/publish`, { force }),
  reject: (id: number, note: string | null) => post<C.BatchInfo>(`/batches/${id}/reject`, { note }),
  state: () => get<C.StateAnswer>('/admin/state'),
  callers: () => get<C.CallerInfo[]>('/admin/callers'),
  directory: () => get<C.DirectoryAnswer>('/admin/directory'),
  disconnect: (id: string) => ask<null>('DELETE', `/api/v1/admin/connections/${encodeURIComponent(id)}`),
  activity: (question: { limit?: number; before?: string; actor?: string; kind?: string }) => get<C.ActivityAnswer>('/admin/activity', question),
};

const step = <T>(path: string, body?: object) => request<T>('POST', `/auth/${path}`, { body });

/** The steps of signing in. They answer with a cookie that no script can read. */
export const auth = {
  options: () => request<C.SignInOptions>('GET', '/auth/options'),
  sendCode: (email: string) => step<null>('code', { email }),
  redeemCode: (email: string, code: string) => step<null>('code/redeem', { email, code }),
  beginPasskey: () => step<C.PasskeyCeremony<PublicKeyCredentialRequestOptionsJSON>>('passkey/begin'),
  redeemPasskey: (ceremonyId: string, credential: AuthenticationResponseJSON) => step<null>('passkey', { ceremonyId, credential }),
  beginNewPasskey: () => step<C.PasskeyCeremony<PublicKeyCredentialCreationOptionsJSON>>('passkeys/begin'),
  addPasskey: (ceremonyId: string, credential: RegistrationResponseJSON) => step<null>('passkeys', { ceremonyId, credential }),
  signOut: () => step<null>('sign-out'),
};
