import type * as C from '../src/api/contracts';

const DAY = 86_400_000;
const MINUTE = 60_000;
const SOURCES = ['overture', 'osm', 'wikidata'] as const;

const result = (records: number, first: boolean): C.BatchResult => ({
  created: first ? Math.round(records * 0.7) : Math.round(records * 0.004), matched: first ? Math.round(records * 0.3) : Math.round(records * 0.002), merged: first ? 12 : 0,
  changed: first ? 0 : Math.round(records * 0.03), unchanged: first ? 0 : Math.round(records * 0.96), open: first ? 41 : 2, missing: first ? 0 : Math.round(records * 0.004),
  placesChanged: first ? records : Math.round(records * 0.034), seconds: 48, unlinked: 0,
});

/** What the tool says about each source. */
const reports: Record<string, string[]> = {
  overture: ['1204 businesses left out, 87 skipped without a usable name'],
  osm: ['310 skipped without a usable name, 4 without a position', '5120 with opening hours, 5066 of them understood', '  not understood: 31 a time that is no time', '  not understood: 23 sunrise or sunset'],
  wikidata: ['1320 items asked for, 3 of them do not exist any more', '18 skipped without a position, 2 events, 5 without a name', '74 pictures left out, because nobody knows their license or author'],
};
const minutes: Record<string, number> = { overture: 4, osm: 11, wikidata: 96 };

const name = ({ key, name: english, countries, part }: C.RegionInfo): C.RegionName => ({ key, name: english, countries, part });

/** The runs that led to the samples of the regions, the latest first. */
export function runsOf(offers: C.RegionInfo[], now: Date): C.RunInfo[] {
  const at = (time: number) => new Date(time).toISOString();
  const runs: Omit<C.RunInfo, 'id'>[] = offers.filter((region) => region.on).flatMap((region, i) => region.sources.flatMap((source): Omit<C.RunInfo, 'id'>[] => {
    const base = { source: source.source, region: name(region), findings: [], report: [] };
    const begun = now.getTime() - (i * 17 + 9) * MINUTE;
    if (source.state === 'running') return [{ ...base, state: 'running', createdAt: at(begun), startedAt: at(begun) }];
    if (source.state === 'failed') return [{ ...base, state: 'failed', createdAt: at(begun - DAY / 4), startedAt: at(begun - DAY / 4), finishedAt: at(begun - DAY / 4 + 3 * MINUTE), failure: source.failure }];
    if (!source.retrievedAt || !source.records) return [];
    const start = Date.parse(source.retrievedAt) + i * 13 * MINUTE;
    const done: Omit<C.RunInfo, 'id'> = {
      ...base, state: 'published', createdAt: at(start), startedAt: at(start), finishedAt: at(start + (minutes[source.source]! + i) * MINUTE), release: source.release, records: source.records,
      batch: 100 + i, findings: source.source === 'osm' ? [{ code: 'invalid_value', severity: 'warning', count: 3 + i, detail: 'website 3' }] : [], result: result(source.records, source.source === 'wikidata'), report: reports[source.source]!,
    };
    // OpenStreetMap comes more often than the others.
    const earlier = [start - 14 * DAY].filter(() => source.source === 'osm').map((time): typeof done => ({
      ...done, createdAt: at(time), startedAt: at(time), finishedAt: at(time + 12 * MINUTE), release: at(time).slice(0, 10), records: Math.round(source.records! * 0.99), result: result(source.records!, true),
    }));
    if (source.state !== 'review') return [...earlier, done];
    return [done, {
      ...done, state: 'review', createdAt: at(now.getTime() - DAY), startedAt: at(now.getTime() - DAY), finishedAt: at(now.getTime() - DAY + 4 * MINUTE), records: Math.round(source.records * 0.8), batch: source.batch, result: null,
      findings: [{ code: 'many_missing', severity: 'blocking', count: Math.round(source.records * 0.2), detail: '20 % of the records of the region are missing' }],
    }];
  }));
  return runs.sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt)).map((run, i) => ({ id: i + 1, ...run })).reverse();
}

const isOpen = (run: C.RunInfo) => ['waiting', 'running', 'publishing'].includes(run.state);

export function pastRuns(runs: C.RunInfo[], query: URLSearchParams): C.RunsAnswer {
  const [source, region, states, before, limit] = [query.get('source'), query.get('region'), query.get('state')?.split(','), Number(query.get('before') ?? Infinity), Number(query.get('limit') ?? 50)];
  const found = runs.filter((run) => run.id < before && (!source || run.source === source) && (!region || run.region.key === region) && (!states || states.includes(run.state)));
  return { items: found.slice(0, limit), next: found.length > limit ? found[limit - 1]!.id : null };
}

export const defaults = (): C.ScheduleInfo[] => SOURCES.map((source, i) => ({ source, days: [30, 14, 90][i]!, paused: false, from: '21:00', until: '04:00', zone: 'UTC' }));

/** What is asked for goes first. The hours of a source only count for the samples of the settings. */
export function planOf(offers: C.RegionInfo[], runs: C.RunInfo[], schedules: C.ScheduleInfo[], now: Date): C.ScheduleAnswer {
  const upcoming = offers.filter((region) => region.on).flatMap((region) => region.sources.flatMap((source): C.UpcomingRun[] => {
    const schedule = schedules.find((s) => s.source === source.source)!;
    if (schedule.paused || source.state === 'running' || source.state === 'review') return [];
    if (source.state === 'waiting') return [{ source: source.source, region: name(region), at: now.toISOString() }];
    if (source.state === 'failed') return [{ source: source.source, region: name(region), at: source.dueAt! }];
    const night = new Date(Date.parse(source.retrievedAt!) + schedule.days * DAY);
    night.setUTCHours(21, 0, 0, 0);
    return [{ source: source.source, region: name(region), at: night.toISOString() }];
  })).sort((a, b) => Date.parse(a.at) - Date.parse(b.at));
  return {
    tool: { version: '1.0.0', seenAt: now.toISOString(), present: true }, current: runs.filter(isOpen), upcoming: upcoming.slice(0, 8), upcomingCount: upcoming.length,
    sources: schedules.map((schedule) => ({ ...schedule, nextAt: upcoming.find((u) => u.source === schedule.source)?.at })),
  };
}
