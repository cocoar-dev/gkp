import type * as C from './contracts';

/** An answer of the API that is no success. `code` is one of the codes of the contract or `http_<status>`. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    readonly detail: string | null,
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
  throw new ApiError(response.status, problem?.code ?? `http_${response.status}`, problem?.detail ?? null);
}

function isPlaceAnswer(content: unknown): boolean {
  return typeof content === 'object' && content !== null && 'resolution' in content;
}

const get = <T>(path: string, query?: Query, signal?: AbortSignal) => request<T>('GET', `/api/v1${path}`, { query, signal });
const post = <T>(path: string, body?: object) => request<T>('POST', `/api/v1${path}`, { body });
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
  me: () => get<C.MeAnswer>('/me'),
  reference: () => get<C.ReferenceAnswer>('/reference'),
  overview: () => get<C.OverviewAnswer>('/overview'),
  search: (question: SearchQuestion, signal?: AbortSignal) => get<C.SearchAnswer>('/places', { ...question }, signal),
  place: (id: string) => get<C.PlaceAnswer>(place(id)),
  hours: (id: string, from: string, until: string) => get<C.HoursAnswer>(`${place(id)}/hours`, { from, until, at: 'now' }),
  sources: (id: string) => get<C.PlaceSources>(`${place(id)}/sources`),
  history: (id: string) => get<C.HistoryItem[]>(`${place(id)}/history`),
  create: (body: C.CreatePlace) => post<C.PlaceAnswer>('/places', body),
  similar: (body: C.SimilarQuestion) => post<C.SimilarPlace[]>('/places/similar', body),
  edit: (id: string, body: C.EditPlace) => request<C.PlaceAnswer>('PUT', `/api/v1${place(id)}/entries`, { body }),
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
  intake: () => get<C.IntakeInfo[]>('/intake'),
  seal: (id: number) => post<C.BatchInfo>(`/intake/${id}/seal`),
  batches: () => get<C.BatchInfo[]>('/batches'),
  batch: (id: number) => get<C.BatchInfo>(`/batches/${id}`),
  publish: (id: number, force: boolean) => post<C.BatchInfo>(`/batches/${id}/publish`, { force }),
  reject: (id: number, note: string | null) => post<C.BatchInfo>(`/batches/${id}/reject`, { note }),
  state: () => get<C.StateAnswer>('/admin/state'),
  callers: () => get<C.CallerInfo[]>('/admin/callers'),
  directory: () => get<C.DirectoryAnswer>('/admin/directory'),
  disconnect: (id: string) => request<null>('DELETE', `/api/v1/admin/connections/${encodeURIComponent(id)}`),
  activity: (question: { limit?: number; before?: string; actor?: string; kind?: string }) => get<C.ActivityAnswer>('/admin/activity', question),
  signOut: () => request<null>('POST', '/auth/sign-out'),
};
