import { randomBytes } from 'node:crypto';
import type { IncomingMessage, ServerResponse } from 'node:http';
import reference from '../../../database/reference/categories.json' with { type: 'json' };
import type * as C from '../src/api/contracts';
import { ATTRIBUTES, canonical } from '../src/domain/attributes';
import { addDays } from '../src/domain/days';
import { type MockPlace, type MockReport, ambiguous, batches, callers, directory, editorName, enter, imported, intake, places, record, reports, reviews, sources, users } from './data';
import { now } from './now';
import { defaults, pastRuns, planOf, runsOf } from './runs';
import { description, tile } from './town';
import { regionsAt, shapes } from './world';

// Answers the API contract from memory while the UI is developed. It is no second implementation of the rules:
// search, matching and hours are only as good as a screen needs them. A restart of the dev server resets it.

let revision = 20;

const regions: C.CoverageInfo[] = [
  { source: 'overture', region: 'sample-city', release: '2026-11-19.0', records: 24, retrievedAt: '2026-12-02T06:00:00Z', bounds: [...imported] },
  // The newer delivery is blocked, so this one stays until it is too old.
  { source: 'osm', region: 'sample-city', release: '2026-09-25', records: 3, retrievedAt: '2026-10-01T05:00:00Z', bounds: [...imported] },
];

/** The regions that can be kept up to date, and the town that was imported by hand. */
const offers: C.RegionInfo[] = [
  ...regionsAt(now(), editorName),
  {
    key: 'sample-city', countries: [], part: false, offered: false, on: false, state: 'imported',
    sources: regions.map(({ source, release, records, retrievedAt }) => ({ source, state: 'current', records, release, retrievedAt })),
  },
];

const runs = runsOf(offers, now());
const schedules = defaults();
const plan = () => planOf(offers, runs, schedules, now());

class Problem extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    detail: string,
    readonly retryAfter?: number,
  ) {
    super(detail);
  }
}

const { groups, features } = reference;
const categories = reference.categories.map((c) => ({ ...c, emoji: 'emoji' in c && c.emoji ? c.emoji : groups.find((g) => g.key === c.group)!.emoji }));

const fold = (text: string) =>
  text.toLowerCase().normalize('NFD').replace(/\p{M}/gu, '').replaceAll('ß', 'ss');

function metresBetween(a: C.Position, b: C.Position): number {
  const x = (b.lon - a.lon) * Math.cos(((a.lat + b.lat) / 2) * (Math.PI / 180));
  return Math.hypot(x, b.lat - a.lat) * 111_195;
}

const find = (id: string): MockPlace => {
  const place = places.find((p) => p.id === id);
  if (!place) throw new Problem(404, 'not_found', 'No place has this identifier.');
  return place;
};
const mergedInto = (place: MockPlace) => places.filter((p) => p.mergedInto === place.id);

function facts(place: MockPlace): Record<string, C.Fact> {
  const family = [place, ...mergedInto(place)];
  const result: Record<string, C.Fact> = {};
  for (const attribute of ATTRIBUTES) {
    const entry = family.flatMap((p) => p.entries).find((e) => e.attribute === attribute && !e.retractedRevision);
    const claims = family
      .flatMap((p) => p.records)
      .filter((r) => attribute in r.claims)
      .map((r) => ({
        value: r.claims[attribute]!,
        source: { key: r.source, name: r.sourceName, license: sources.find((s) => s.key === r.source)!.license, externalId: r.externalId, release: r.release },
      }));
    const all: C.FactAlternative[] = [...(entry ? [{ value: entry.value, source: entry.source }] : []), ...claims];
    const [published, ...others] = all;
    if (!published) continue;
    const alternatives = others.filter((o, i) => canonical(o.value) !== canonical(published.value) && others.findIndex((x) => canonical(x.value) === canonical(o.value)) === i);
    const known = entry && family.map((p) => p.known.get(entry.id)).find(Boolean);
    const surprising = claims.some((c) => canonical(c.value) !== canonical(published.value) && !known?.includes(JSON.stringify(c.value)));
    // Two sources measure the position a few metres apart, and another spelling is no contradiction.
    result[attribute] = { ...published, state: entry && !entry.source.pinned && surprising ? 'conflicting' : 'known', alternatives };
  }
  return result;
}

function profile(place: MockPlace): C.PlaceProfile {
  const all = facts(place);
  const value = <T>(attribute: string) => all[attribute]?.value as T;
  return {
    id: place.id,
    revision: place.revision,
    name: value('name'),
    aliases: value('aliases') ?? [],
    category: value('category'),
    features: value('features') ?? [],
    position: value('position'),
    // The service has more reasons. The sample data have only this one.
    positionDoubtful: (all.position!.source.key !== 'editorial' && !value<C.Address | undefined>('address')?.street && !all.phone && !all.website) || undefined,
    timeZone: 'Europe/Vienna',
    address: value('address'),
    website: value('website'),
    phone: value('phone'),
    email: value('email'),
    operatingStatus: value('operating_status') ?? 'unknown',
    openingHours: value('opening_hours'),
    visitMinutes: value('visit_minutes'),
    shortDescription: value('short_description'),
    description: value('description'),
    image: value('image'),
    curated: [place, ...mergedInto(place)].some((p) => p.entries.some((e) => !e.retractedRevision)),
    conflicts: Object.keys(all).filter((a) => all[a]!.state === 'conflicting'),
    facts: all,
  };
}

function summary(place: MockPlace, from?: C.Position, at?: string): C.PlaceSummary {
  const { id, name, category, features, position, positionDoubtful, timeZone, address, shortDescription, image, operatingStatus, curated, conflicts, facts, openingHours } = profile(place);
  const sources = [...new Set(Object.values(facts).map((fact) => fact.source.key))].sort();
  return { id, name, category, features, position, positionDoubtful, timeZone, address, shortDescription, image, operatingStatus, sources, curated, conflicts, metres: from && metresBetween(from, position), opening: at ? openingAt({ operatingStatus, openingHours }, at) : undefined };
}

function answer(id: string): C.PlaceAnswer {
  if (id === ambiguous.id) return { id, resolution: 'ambiguous', revision, candidates: ambiguous.candidates.map((c) => summary(find(c))) };
  const place = places.find((p) => p.id === id);
  if (!place) return { id, resolution: 'unknown_id', revision };
  if (place.mergedInto) return { id, resolution: 'redirected', revision, place: profile(find(place.mergedInto)) };
  return { id, resolution: place.withdrawn ? 'withdrawn' : 'active', revision, place: profile(place) };
}

const active = () => places.filter((p) => !p.withdrawn && !p.mergedInto);

function search(query: URLSearchParams): C.SearchAnswer {
  const words = fold(query.get('q') ?? '').split(/\s+/).filter(Boolean);
  const list = (name: string) => (query.get(name) ?? '').split(',').filter(Boolean);
  const [wanted, besides] = [list('category'), list('feature')];
  const box = query.get('bbox')?.split(',').map(Number) as [number, number, number, number] | undefined;
  const from = query.has('lat') ? { lat: Number(query.get('lat')), lon: Number(query.get('lon')) } : undefined;
  if (!words.length && !box && !from) throw new Problem(400, 'invalid', 'A search needs a text or an area.');
  const limit = Number(query.get('limit') ?? 50);
  const radius = Number(query.get('radius') ?? Infinity);
  const states = list('opening');
  const at = moment(query.get('at') ?? (states.length ? 'now' : null));
  const items = active()
    .map((p) => summary(p, from, at))
    .filter((p) => {
      const category = categories.find((c) => c.key === p.category)!;
      const group = groups.find((g) => g.key === category.group)!;
      const known = features.filter((f) => p.features.some((has) => has.key === f.key));
      const text = fold([p.name, category.de, category.en, group.de, group.en, p.address?.street, ...known.flatMap((f) => [f.de, f.en])].join(' '));
      const { lat, lon } = p.position;
      return (
        words.every((w) => text.includes(w)) &&
        (!wanted.length || wanted.includes(category.key) || wanted.includes(group.key)) &&
        (!besides.length || known.some((f) => besides.includes(f.key))) &&
        (!states.length || states.includes(p.opening!.status)) &&
        (p.metres == null || p.metres <= radius) &&
        (!box || (lon >= box[0] && lat >= box[1] && lon <= box[2] && lat <= box[3])) &&
        (query.get('includeClosed') === 'true' || p.operatingStatus !== 'permanently_closed')
      );
    })
    .sort((a, b) => Number(!!a.positionDoubtful) - Number(!!b.positionDoubtful));
  const [west, south, east, north] = imported;
  const coverage: C.Coverage = !box
    ? 'unknown'
    : box[0] >= west && box[1] >= south && box[2] <= east && box[3] <= north
      ? 'covered'
      : box[0] > east || box[2] < west || box[1] > north || box[3] < south
        ? 'none'
        : 'partly';
  return { revision, coverage, truncated: items.length > limit, items: items.slice(0, limit) };
}

type Openable = Pick<C.PlaceProfile, 'operatingStatus' | 'openingHours'>;

/** Every sample says that its hours hold on public holidays, so that no rule for them is needed here. */
function hoursOfDay({ operatingStatus, openingHours: schedule }: Openable, date: string): C.HoursDay {
  if (operatingStatus === 'permanently_closed' || operatingStatus === 'temporarily_closed') {
    return { date, status: operatingStatus === 'permanently_closed' ? 'closed' : 'unknown', reason: operatingStatus, intervals: [] };
  }
  const weekday = (['su', 'mo', 'tu', 'we', 'th', 'fr', 'sa'] as const)[new Date(`${date}T00:00:00Z`).getUTCDay()]!;
  const exception = schedule?.exceptions?.findLast((e) => e.from <= date && date <= e.until);
  const rule = exception ?? schedule?.weekly?.findLast((w) => w.days.includes(weekday));
  return {
    date,
    status: !rule ? 'unknown' : rule.intervals.length ? 'open' : 'closed',
    reason: exception ? 'exception' : rule ? 'weekly' : 'not_covered',
    note: exception?.note,
    intervals: (rule?.intervals ?? []).map((i) => ({ ...i, untilNextDay: i.until <= i.from, lastAdmissionNextDay: i.until <= i.from && !!i.lastAdmission && i.lastAdmission < i.from })),
  };
}

const local = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Vienna', dateStyle: 'short', timeStyle: 'short' });

/** The moment a question is about, in the time of the sample town. */
function moment(text: string | null): string | undefined {
  if (!text) return undefined;
  if (text === 'now') return local.format(now()).replace(' ', 'T');
  if (!/^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(text)) throw new Problem(400, 'invalid', "'at' is 'now' or a time such as 2026-12-26T18:00.");
  return text;
}

function openingAt(place: Openable, at: string): C.OpeningAt {
  const date = at.slice(0, 10);
  const days = Array.from({ length: 9 }, (_, i) => hoursOfDay(place, addDays(date, i - 1)));
  const spans: { from: string; until: string }[] = [];
  for (const { date: day, intervals } of days) {
    for (const { from, until, untilNextDay } of intervals) {
      const end = untilNextDay || until === '24:00' ? `${addDays(day, 1)}T${until === '24:00' ? '00:00' : until}` : `${day}T${until}`;
      const last = spans.at(-1);
      if (last && last.until >= `${day}T${from}`) last.until = end;
      else spans.push({ from: `${day}T${from}`, until: end });
    }
  }
  const now = spans.find((s) => s.from <= at && at < s.until);
  if (now) return { at, status: 'open', changesAt: now.until };
  if (days[1]!.status === 'unknown') return { at, status: 'unknown' };
  const next = spans.find((s) => s.from > at);
  const unsure = days.slice(1).find((day) => day.status === 'unknown');
  // The day before the next opening could be open too.
  return { at, status: 'closed', changesAt: next && !(unsure && unsure.date < next.from.slice(0, 10)) ? next.from : undefined };
}

function hours(id: string, from: string, until: string, at: string | undefined): C.HoursAnswer {
  const { place } = answer(id);
  if (!place) throw new Problem(404, 'not_found', 'No place has this identifier.');
  const days: C.HoursDay[] = [];
  for (let date = from; date <= until; date = addDays(date, 1)) days.push(hoursOfDay(place, date));
  const fact = place.facts.opening_hours;
  return { id, revision, known: !!place.openingHours, state: fact?.state ?? 'known', timeZone: place.timeZone, holidaysKnown: true, source: fact?.source, days, opening: at ? openingAt(place, at) : undefined };
}

function overview(): C.OverviewAnswer {
  const all = active().map(profile).filter((p) => p.operatingStatus !== 'permanently_closed');
  const keys = [...new Set(all.map((p) => p.category))];
  return {
    revision,
    places: all.length,
    categories: keys.map((key) => {
      const those = all.filter((p) => p.category === key);
      return { key, count: those.length, image: those.find((p) => p.image)?.image };
    }),
  };
}

function similar(question: C.SimilarQuestion): C.SimilarPlace[] {
  const words = new Set(fold(question.name).split(/\s+/).filter((w) => w.length > 2));
  return active()
    .map((p) => {
      const place = summary(p, question.position);
      const shared = fold(place.name).split(/\s+/).filter((w) => words.has(w)).length;
      const name = Math.round((shared / Math.max(1, words.size)) * 100) / 100;
      const reasons = place.category === question.category ? ['same_kind'] : [];
      return { place, evidence: { verdict: name > 0.9 ? 'same' : 'uncertain', metres: Math.round(place.metres!), name, reasons } };
    })
    .filter(({ evidence }) => evidence.metres < 250 && evidence.name >= 0.5);
}

/** Every change of a place: checks the revision, writes the history and answers with the result. */
function change(id: string, expected: number, action: string, note: string | null | undefined, apply: (place: MockPlace) => void): C.PlaceAnswer {
  const place = find(id);
  const holder = place.mergedInto ? find(place.mergedInto) : place;
  if (holder.revision !== expected) throw new Problem(409, 'revision_changed', `The place is at revision ${holder.revision}.`);
  const before = facts(holder);
  revision++;
  apply(place);
  const after = facts(holder);
  if (!after.name || !after.category || !after.position) throw new Problem(409, 'conflict', 'A place needs a name, a category and a position.');
  holder.revision = place.revision = revision;
  const changes = ATTRIBUTES.filter((a) => canonical(before[a]?.value) !== canonical(after[a]?.value)).map((attribute) => ({
    attribute,
    before: before[attribute]?.value ?? null,
    after: after[attribute]?.value ?? null,
  }));
  holder.history.unshift({ revision, at: now().toISOString(), actor: editorName, action, note: note ?? null, changes });
  return answer(id);
}

function write(place: MockPlace, entries: C.EntryInput[], retract: string[] = []): void {
  for (const entry of place.entries) {
    if (!entry.retractedRevision && (retract.includes(entry.attribute) || entries.some((e) => e.attribute === entry.attribute))) {
      entry.retractedBy = editorName;
      entry.retractedRevision = revision;
    }
  }
  for (const { attribute, value, pinned, validUntil, origin } of entries) {
    enter(place, attribute, value, revision, { ...origin, pinned: pinned ?? false, validUntil, recordedAt: now().toISOString() });
  }
}

function create(entries: C.EntryInput[]): C.PlaceAnswer {
  for (const needed of ['name', 'category', 'position']) {
    if (!entries.some((e) => e.attribute === needed)) throw new Problem(400, 'invalid', `A place needs '${needed}'.`);
  }
  revision++;
  const place: MockPlace = { id: crypto.randomUUID(), revision, withdrawn: false, mergedInto: null, entries: [], known: new Map(), records: [], history: [] };
  write(place, entries);
  place.history.push({ revision, at: now().toISOString(), actor: editorName, action: 'create', note: null, changes: entries.map((e) => ({ attribute: e.attribute, after: e.value })) });
  places.push(place);
  return answer(place.id);
}

function quality(): C.QualityAnswer {
  const profiles = active().map(profile);
  const count = (keys: string[]): C.CountItem[] =>
    [...new Set(keys)].map((key) => ({ key, count: keys.filter((k) => k === key).length })).sort((a, b) => b.count - a.count);
  return {
    revision,
    places: profiles.length,
    curated: profiles.filter((p) => p.curated).length,
    withdrawn: places.filter((p) => p.withdrawn).length,
    merged: places.filter((p) => p.mergedInto).length,
    withConflicts: profiles.filter((p) => p.conflicts.length).length,
    openReviews: reviews.length,
    categories: count(profiles.map((p) => p.category)),
    operatingStatus: count(profiles.map((p) => p.operatingStatus)),
    attributes: ATTRIBUTES.map((key) => ({ key, count: profiles.filter((p) => p.facts[key]).length })),
    coverage: regions,
  };
}

function reviewList(kind: string | null): C.ReviewList {
  const items = reviews
    .filter((r) => !kind || r.kind === kind)
    .map(({ placeId, candidateIds, ...review }) => {
      const from = (review.proposed ?? review.record.claims).position as unknown as C.Position;
      return {
        ...review,
        place: summary(find(placeId), from),
        candidates: candidateIds.map((c) => ({ place: summary(find(c.id), from), evidence: c.evidence })),
      };
    });
  return { open: reviews.length, items };
}

function decide(id: number, { decision, placeId }: C.DecideReview): null {
  const index = reviews.findIndex((r) => r.id === id);
  const review = reviews[index];
  if (!review) throw new Problem(404, 'not_found', 'Somebody already decided this case.');
  revision++;
  const { claims, source } = review.record;
  const own = find(review.placeId);
  if (decision === 'link' && !placeId) throw new Problem(400, 'invalid', "'link' needs a place.");
  if (review.kind === 'match') {
    if (decision === 'link') own.mergedInto = find(placeId!).id;
    if (decision === 'dismiss') own.withdrawn = true;
  } else if (decision === 'link') {
    find(placeId!).records.push(record(source, { ...review.proposed }, placeId!, { linkKind: 'manual', linkedBy: editorName }));
  } else if (decision === 'create') {
    const created = create(Object.entries(review.proposed ?? claims).map(([attribute, value]) => ({ attribute, value })));
    find(created.id).records.push(record(source, { ...review.proposed }, created.id, { linkKind: 'created', linkedBy: editorName }));
  } else if (decision === 'keep') {
    own.records[0]!.claims = { ...review.proposed };
  }
  reviews.splice(index, 1);
  return null;
}

const isEditor = (user: string) => users[user]!.permissions.includes('edit');

function reportInfo({ placeId, placeRevision, ...report }: MockReport, user: string): C.ReportInfo {
  const reported = find(placeId);
  const place = reported.mergedInto ? find(reported.mergedInto) : reported;
  const decisions = report.decisions.map((d) => (isEditor(user) ? d : { ...d, by: undefined, revision: undefined }));
  return { ...report, place: summary(place), placeChanged: place.revision > placeRevision, decisions };
}

function reportList(query: URLSearchParams, user: string): C.ReportList {
  const mine = reports.filter((r) => isEditor(user) || r.reportedBy === users[user]!.name);
  const states = query.get('status')?.split(',');
  const family = query.has('place') ? [query.get('place'), ...mergedInto(find(query.get('place')!)).map((p) => p.id)] : null;
  const items = mine.filter((r) => (!states || states.includes(r.status)) && (!family || family.includes(r.placeId)));
  return { open: mine.filter((r) => r.status === 'open').length, items: items.slice(0, Number(query.get('limit') ?? 50)).map((r) => reportInfo(r, user)) };
}

function report(id: string, { topic, text }: C.CreateReport, user: string): C.ReportInfo {
  if (topic === 'other' && !text) throw new Problem(400, 'invalid', "'other' needs a text.");
  const place = find(id);
  const added: MockReport = { id: Math.max(0, ...reports.map((r) => r.id)) + 1, placeId: id, placeRevision: place.revision, topic, text, reportedBy: users[user]!.name, reportedAt: now().toISOString(), status: 'open', decisions: [] };
  reports.unshift(added);
  return reportInfo(added, user);
}

function decideReport(id: number, { status, note }: C.DecideReport, by: string, settledBy?: number): MockReport {
  const found = reports.find((r) => r.id === id);
  if (!found) throw new Problem(404, 'not_found', `There is no report ${id}.`);
  if ((found.status === 'open') === (status === 'open')) throw new Problem(409, 'conflict', `The report is ${found.status} already.`);
  found.status = status;
  found.decisions.push({ status, note, at: now().toISOString(), by, revision: settledBy });
  return found;
}

const batch = (id: number): C.BatchInfo => {
  const found = batches.find((b) => b.id === id);
  if (!found) throw new Problem(404, 'not_found', 'There is no such batch.');
  return found;
};

const offer = (key: string): C.RegionInfo => {
  const found = offers.find((o) => o.key === key);
  if (!found) throw new Problem(404, 'not_found', `There is no region '${key}'.`);
  return found;
};

function choose(key: string, on: boolean): C.RegionInfo {
  const region = offer(key);
  if (on && !region.offered) throw new Problem(409, 'conflict', 'No import tool can fetch this region by itself.');
  region.on = on;
  region.chosenBy = editorName;
  region.chosenAt = now().toISOString();
  region.state = on ? 'waiting' : region.sources.some((s) => s.records) ? 'imported' : 'available';
  region.sources = on
    ? ['overture', 'osm', 'wikidata'].map((source) => ({ ...region.sources.find((s) => s.source === source), source, state: 'waiting' }))
    : region.sources.filter((s) => s.records).map((s) => ({ ...s, state: 'current', dueAt: null }));
  return region;
}

function setSchedule(source: string, change: C.ChangeSchedule): C.ScheduleAnswer {
  const schedule = schedules.find((s) => s.source === source);
  if (!schedule) throw new Problem(404, 'not_found', `The service does not fetch a source '${source}'.`);
  Object.assign(schedule, change, { changedBy: editorName, changedAt: now().toISOString() });
  return plan();
}

function start({ source, region }: { source: string; region?: string }): C.ScheduleAnswer {
  if (schedules.find((s) => s.source === source)?.paused) throw new Problem(409, 'conflict', 'The source is paused.');
  for (const one of offers.filter((o) => o.on && (!region || o.key === region))) {
    for (const s of one.sources) if (s.source === source && s.state !== 'running') s.state = 'waiting';
  }
  return plan();
}

function seal(id: number): C.BatchInfo {
  const index = intake.findIndex((i) => i.id === id && i.complete);
  if (index < 0) throw new Problem(409, 'conflict', 'The delivery is not complete.');
  const [{ source, release, region, retrievedAt, records }] = intake.splice(index, 1) as [C.IntakeInfo];
  const sealed: C.BatchInfo = {
    id: Math.max(...batches.map((b) => b.id)) + 1,
    source, release, region, retrievedAt, sealedAt: now().toISOString(), sealedBy: editorName, records: records ?? 0,
    status: 'checked', findings: [{ code: 'unknown_category', severity: 'info', count: 1 }], result: null,
  };
  batches.unshift(sealed);
  return sealed;
}

function publish(id: number, force: boolean): C.BatchInfo {
  const target = batch(id);
  if (target.status !== 'checked' && !(target.status === 'blocked' && force)) throw new Problem(409, 'conflict', `The batch is ${target.status}.`);
  target.status = 'publishing';
  setTimeout(() => {
    target.status = 'published';
    target.decidedBy = editorName;
    target.publishedRevision = ++revision;
    target.result = { created: 1, matched: 2, merged: 1, changed: 3, unchanged: Math.max(0, target.records - 6), open: 0, missing: 1, placesChanged: 5, seconds: 2.1, unlinked: 0 };
  }, 2500);
  return target;
}

/** Everything the samples say about what was done, the latest first. */
function activity(query: URLSearchParams): C.ActivityAnswer {
  const nothing = { note: null, place: null, revision: null, report: null, batch: null };
  const about = (id: string) => ({ id, name: summary(find(id)).name });
  const done: C.ActivityItem[] = [
    ...places.flatMap((p) => p.history.map(({ at, actor, action, note, revision }) => ({ ...nothing, at, actor, kind: action, note: note ?? null, place: about(p.id), revision }))),
    ...reports.flatMap((r) => [
      { ...nothing, at: r.reportedAt, actor: r.reportedBy, kind: 'report', note: r.text ?? null, place: about(r.placeId), report: r.id },
      ...r.decisions.map((d) => ({ ...nothing, at: d.at, actor: d.by!, kind: `report_${d.status}`, note: d.note ?? null, place: about(r.placeId), report: r.id })),
    ]),
    ...batches.map((b) => ({ ...nothing, at: b.sealedAt, actor: b.sealedBy, kind: 'seal', note: `${b.source} ${b.release} ${b.region}`, batch: b.id })),
  ];
  const [actor, kinds, before, limit] = [query.get('actor'), query.get('kind')?.split(','), Number(query.get('before') ?? 0), Number(query.get('limit') ?? 10)];
  const asked = done.filter((item) => (!actor || item.actor === actor) && (!kinds || kinds.includes(item.kind))).sort((a, b) => Date.parse(b.at) - Date.parse(a.at));
  return { items: asked.slice(before, before + limit), next: asked.length > before + limit ? String(before + limit) : null };
}

const started = now().toISOString();

function state(): C.StateAnswer {
  const ages = regions.map(({ source, region, release, retrievedAt }) => {
    const ageDays = Math.floor((now().getTime() - Date.parse(retrievedAt)) / 86_400_000);
    return { source, name: sources.find((s) => s.key === source)!.name, region, release, retrievedAt, ageDays, overdue: ageDays > 60 };
  });
  return {
    service: { version: '0.1.0', startedAt: started },
    database: { version: '18.1', sizeBytes: 48_300_000, migration: '0014_sessions' },
    catalog: { revision, changedAt: started, places: active().length, openReviews: reviews.length, openReports: reports.filter((r) => r.status === 'open').length },
    backup: { finishedAt: started, succeeded: true, sizeBytes: 5_450_000, note: null, lastSuccessAt: started },
    signIn: { kind: 'development', answers: null },
    sources: ages,
    load: { parallel: 16, running: 1, refused: 0 },
    concerns: ['source_overdue'],
  };
}

type Handler = (args: { params: string[]; query: URLSearchParams; body: never; origin: string; user: string; signedIn: boolean }) => unknown;

/** Signs in as the user, or out with `nobody`. */
class Session {
  constructor(readonly user: string) {}
}

const CODE = '123456';
const challenge = () => randomBytes(32).toString('base64url');

/** The sign-in. `123456` is the code of everybody, and any passkey will do. */
const steps: Record<string, (body: { email?: string; code?: string }) => unknown> = {
  'GET /auth/options': (): C.SignInOptions => ({ ownPage: true }),
  'POST /auth/code': ({ email }) => {
    if (email!.startsWith('often@')) throw new Problem(429, 'rate_limited', 'Too many attempts. Try again later.', 720);
    return null;
  },
  'POST /auth/code/redeem': ({ email, code }) => {
    if (code !== CODE) throw new Problem(400, 'code_invalid', 'The provider did not accept this. It may be used or too old.');
    if (email!.startsWith('careful@')) throw new Problem(400, 'second_factor', 'This account needs a second factor. The page of the provider asks for it.');
    return new Session(email!.split('@')[0]! in users ? email!.split('@')[0]! : 'reader');
  },
  'POST /auth/passkey/begin': (): C.PasskeyCeremony<PublicKeyCredentialRequestOptionsJSON> => ({
    ceremonyId: 'use',
    options: { challenge: challenge(), rpId: 'localhost', userVerification: 'required', allowCredentials: [] },
  }),
  'POST /auth/passkey': () => new Session('carer'),
  'POST /auth/passkeys/begin': (): C.PasskeyCeremony<PublicKeyCredentialCreationOptionsJSON> => ({
    ceremonyId: 'new',
    options: {
      challenge: challenge(),
      rp: { id: 'localhost', name: 'Samples' },
      user: { id: randomBytes(16).toString('base64url'), name: 'sam@example.org', displayName: 'Sam Probe' },
      pubKeyCredParams: [{ type: 'public-key', alg: -7 }],
      authenticatorSelection: { residentKey: 'required', userVerification: 'required' },
    },
  }),
  'POST /auth/passkeys': () => null,
  'POST /auth/sign-out': () => new Session('nobody'),
};

const edit = (action: string, apply: (place: MockPlace, body: C.EditPlace & C.MergePlace) => void): Handler =>
  ({ params, body }) => {
    const request = body as C.EditPlace & C.MergePlace;
    const settles = request.report;
    if (settles && reports.find((r) => r.id === settles)?.status !== 'open') throw new Problem(409, 'conflict', 'The report is not open any more.');
    const result = change(params[0]!, request.expectedRevision, action, request.note, (place) => apply(place, request));
    if (settles) decideReport(settles, { status: 'done' }, editorName, revision);
    return result;
  };

const routes: [method: string, path: RegExp, handler: Handler][] = [
  ['GET', /^\/me$/, ({ origin, user, signedIn }): C.MeAnswer => ({
    id: user,
    ...users[user]!,
    signIn: signedIn ? 'oidc' : 'development',
    passkeys: signedIn,
    map: { tilesUrl: `${origin}/mock-map.json`, glyphsUrl: `${origin}/mock-map/letters/{fontstack}/{range}.pbf` },
    agentAddress: 'https://places.example/mcp',
    peopleAddress: users[user]!.permissions.includes('admin') ? 'https://id.example/people' : null,
    hasDirectory: users[user]!.permissions.includes('admin'),
  })],
  ['GET', /^\/overview$/, overview],
  ['GET', /^\/reference$/, (): C.ReferenceAnswer => ({ groups, categories, features, sources: [{ key: 'editorial', name: 'Editorial' }, ...sources], attributes: [...ATTRIBUTES], coverage: regions })],
  ['GET', /^\/places$/, ({ query }) => search(query)],
  ['POST', /^\/places$/, ({ body }) => create((body as C.CreatePlace).entries)],
  ['POST', /^\/places\/similar$/, ({ body }) => similar(body)],
  ['GET', /^\/places\/([^/]+)$/, ({ params }) => answer(params[0]!)],
  ['GET', /^\/places\/([^/]+)\/hours$/, ({ params, query }) => hours(params[0]!, query.get('from')!, query.get('until')!, moment(query.get('at')))],
  ['GET', /^\/places\/([^/]+)\/history$/, ({ params }) => find(params[0]!).history],
  ['GET', /^\/places\/([^/]+)\/sources$/, ({ params }): C.PlaceSources => {
    const place = find(params[0]!);
    const merged = mergedInto(place);
    return { entries: [place, ...merged].flatMap((p) => p.entries), records: [place, ...merged].flatMap((p) => p.records), merged: merged.map((p) => summary(p)) };
  }],
  ['PUT', /^\/places\/([^/]+)\/entries$/, edit('edit', (place, body) => write(place, body.entries ?? [], body.retract ?? []))],
  ['POST', /^\/places\/([^/]+)\/withdraw$/, edit('withdraw', (place) => { place.withdrawn = true; })],
  ['POST', /^\/places\/([^/]+)\/reinstate$/, edit('reinstate', (place) => { place.withdrawn = false; })],
  ['POST', /^\/places\/([^/]+)\/unmerge$/, edit('unmerge', (place) => { place.mergedInto = null; })],
  ['POST', /^\/places\/([^/]+)\/merge$/, edit('merge', (place, body) => {
    for (const other of mergedInto(place)) other.mergedInto = body.into;
    place.mergedInto = find(body.into).id;
  })],
  ['GET', /^\/quality$/, quality],
  ['GET', /^\/reviews$/, ({ query }) => reviewList(query.get('kind'))],
  ['POST', /^\/reviews\/(\d+)\/decide$/, ({ params, body }) => decide(Number(params[0]), body)],
  ['GET', /^\/reports$/, ({ query, user }) => reportList(query, user)],
  ['POST', /^\/places\/([^/]+)\/reports$/, ({ params, body, user }) => report(params[0]!, body, user)],
  ['POST', /^\/reports\/(\d+)\/decide$/, ({ params, body, user }) => reportInfo(decideReport(Number(params[0]), body, users[user]!.name), user)],
  ['GET', /^\/admin\/state$/, state],
  ['GET', /^\/admin\/callers$/, () => callers],
  ['GET', /^\/admin\/directory$/, () => directory],
  ['DELETE', /^\/admin\/connections\/([^/]+)$/, ({ params }) => {
    const index = directory.connections.findIndex((c) => c.id === params[0]);
    if (index < 0) throw new Problem(404, 'not_found', 'There is no such connection.');
    directory.connections.splice(index, 1);
    return null;
  }],
  ['GET', /^\/admin\/activity$/, ({ query }) => activity(query)],
  ['GET', /^\/regions$/, (): C.RegionsAnswer => ({ tool: { version: '1.0.0', seenAt: now().toISOString(), present: true }, regions: offers })],
  ['GET', /^\/regions\/map$/, () => shapes({ key: 'sample-city', bounds: imported })],
  ['PUT', /^\/regions\/([^/]+)$/, ({ params, body }) => choose(params[0]!, (body as C.RegionInfo).on)],
  ['POST', /^\/regions\/([^/]+)\/refresh$/, ({ params }) => choose(params[0]!, true)],
  ['GET', /^\/runs$/, ({ query }) => pastRuns(runs, query)],
  ['POST', /^\/runs$/, ({ body }) => start(body)],
  ['GET', /^\/schedule$/, plan],
  ['PUT', /^\/schedule\/([^/]+)$/, ({ params, body }) => setSchedule(params[0]!, body)],
  ['GET', /^\/intake$/, () => intake],
  ['POST', /^\/intake\/(\d+)\/seal$/, ({ params }) => seal(Number(params[0]))],
  ['GET', /^\/batches$/, () => batches],
  ['GET', /^\/batches\/(\d+)$/, ({ params }) => batch(Number(params[0]))],
  ['POST', /^\/batches\/(\d+)\/publish$/, ({ params, body }) => publish(Number(params[0]), (body as { force: boolean }).force)],
  ['POST', /^\/batches\/(\d+)\/reject$/, ({ params }) => Object.assign(batch(Number(params[0])), { status: 'rejected', decidedBy: editorName })],
];

async function readBody(request: IncomingMessage): Promise<never> {
  let text = '';
  for await (const chunk of request) text += chunk;
  return (text ? JSON.parse(text) : {}) as never;
}

async function respond(request: IncomingMessage, response: ServerResponse, next: () => void): Promise<void> {
  const origin = `http://${request.headers.host}`;
  const url = new URL(request.url ?? '/', origin);
  if (url.pathname === '/mock-map.json') {
    response.setHeader('Content-Type', 'application/json').end(JSON.stringify(description(origin)));
    return;
  }
  const [, z, x, y] = /^\/mock-map\/(\d+)\/(\d+)\/(\d+)\.pbf$/.exec(url.pathname) ?? [];
  if (z && x && y) {
    response.setHeader('Content-Type', 'application/x-protobuf').end(tile(Number(z), Number(x), Number(y)));
    return;
  }
  const answerStep = steps[`${request.method} ${url.pathname}`];
  if (!answerStep && !url.pathname.startsWith('/api/v1/')) return next();

  const send = (status: number, body: unknown, type = 'application/json') => {
    response.statusCode = status;
    response.setHeader('Content-Type', type).end(body === null ? '' : JSON.stringify(body));
  };
  try {
    if (request.method !== 'GET' && request.headers['x-gkp-request'] !== '1') throw new Problem(403, 'forbidden', 'The header X-GKP-Request is missing.');
    if (answerStep) {
      const result = answerStep(await readBody(request));
      if (!(result instanceof Session)) return send(result === null ? 204 : 200, result);
      response.setHeader('Set-Cookie', `mock-user=${result.user}; Path=/`);
      return send(204, null);
    }
    const path = url.pathname.slice('/api/v1'.length);
    const cookie = /mock-user=(\w+)/.exec(request.headers.cookie ?? '')?.[1];
    if (cookie === 'nobody') throw new Problem(401, 'unauthenticated', 'Nobody is signed in.');
    // Without the cookie somebody is there who may do everything, as in development.
    const user = cookie ?? 'editor';
    for (const [method, pattern, handler] of routes) {
      const match = pattern.exec(path);
      if (!match || method !== request.method) continue;
      const result = await handler({ params: match.slice(1), query: url.searchParams, body: await readBody(request), origin, user, signedIn: cookie !== undefined });
      const unknown = method === 'GET' && (result as C.PlaceAnswer | null)?.resolution === 'unknown_id';
      return send(result === null ? 204 : unknown ? 404 : 200, result);
    }
    throw new Problem(404, 'not_found', `${request.method} ${path} is not part of the API.`);
  } catch (error) {
    if (!(error instanceof Problem)) throw error;
    if (error.retryAfter) response.setHeader('Retry-After', error.retryAfter);
    send(error.status, { status: error.status, code: error.code, detail: error.message }, 'application/problem+json');
  }
}

export function handle(request: IncomingMessage, response: ServerResponse, next: (error?: unknown) => void): void {
  respond(request, response, next).catch(next);
}
