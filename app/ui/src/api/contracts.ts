import type { FeatureCollection, MultiPolygon, Polygon } from 'geojson';

// The HTTP contract of /api/v1, as app/Gkp.Platform/Api/Contracts.cs declares it.

/** An optional value may be missing or null. */
type Optional<T> = T | null | undefined;

/** The form of a value depends on its attribute, see `attributes.ts`. */
export type JsonValue = string | number | boolean | null | JsonValue[] | { [key: string]: JsonValue };

export interface Position {
  lat: number;
  lon: number;
}

export interface Address {
  street?: Optional<string>;
  postcode?: Optional<string>;
  locality?: Optional<string>;
  region?: Optional<string>;
  country?: Optional<string>;
}

/** A text in the languages it is known in. */
export interface LocalizedText {
  de?: Optional<string>;
  en?: Optional<string>;
}

/** What a place is besides its category. `key` is one of the features of the reference. */
export interface Feature {
  key: string;
  /** The theme of a themed bar, or how to find the door of a hidden one. */
  note?: Optional<LocalizedText>;
}

/** A picture of Wikimedia Commons. Whoever shows it has to name its author and its license next to it. */
export interface Image {
  url: string;
  /** The same picture 330 pixels wide, for a list. */
  smallUrl?: Optional<string>;
  /** The page of the file. */
  page: string;
  author?: Optional<string>;
  license: string;
  licenseUrl?: Optional<string>;
  /** Of the picture at `url`, in pixels. */
  width?: Optional<number>;
  height?: Optional<number>;
}

export type OperatingStatus = 'unknown' | 'operational' | 'temporarily_closed' | 'permanently_closed';

export interface PlaceSummary {
  id: string;
  name: string;
  category: string;
  features: Feature[];
  position: Position;
  /** True when the place may well be somewhere else, otherwise missing. */
  positionDoubtful?: Optional<boolean>;
  timeZone?: Optional<string>;
  address?: Optional<Address>;
  shortDescription?: Optional<LocalizedText>;
  image?: Optional<Image>;
  operatingStatus: OperatingStatus;
  /** The keys of the sources that its facts are from, at least one. */
  sources: string[];
  curated: boolean;
  conflicts: string[];
  metres?: Optional<number>;
  /** Only when the question asked for a moment. */
  opening?: Optional<OpeningAt>;
}

/** Whether a place is open at a moment. */
export interface OpeningAt {
  /** The moment in the time zone of the place, such as `2026-12-26T18:00`. */
  at: string;
  status: 'open' | 'closed' | 'unknown';
  /** When this changes next, in the same time. Missing when nobody can say, or when it does not change. */
  changesAt?: Optional<string>;
}

/** `unknown`: the question named no area. `none`: no source was imported there. */
export type Coverage = 'unknown' | 'none' | 'partly' | 'covered';

export interface SearchAnswer {
  revision: number;
  coverage: Coverage;
  truncated: boolean;
  items: PlaceSummary[];
}

export type Resolution = 'active' | 'redirected' | 'ambiguous' | 'withdrawn' | 'unknown_id';

export interface PlaceAnswer {
  id: string;
  resolution: Resolution;
  revision: number;
  place?: Optional<PlaceProfile>;
  candidates?: Optional<PlaceSummary[]>;
}

export interface PlaceProfile {
  id: string;
  revision: number;
  name: string;
  aliases: string[];
  category: string;
  features: Feature[];
  position: Position;
  positionDoubtful?: Optional<boolean>;
  timeZone?: Optional<string>;
  address?: Optional<Address>;
  website?: Optional<string>;
  phone?: Optional<string>;
  email?: Optional<string>;
  operatingStatus: OperatingStatus;
  openingHours?: Optional<Schedule>;
  visitMinutes?: Optional<number>;
  shortDescription?: Optional<LocalizedText>;
  description?: Optional<string>;
  image?: Optional<Image>;
  curated: boolean;
  conflicts: string[];
  facts: Record<string, Fact>;
}

export type FactState = 'known' | 'conflicting';

export interface Fact {
  value: JsonValue;
  state: FactState;
  source: FactSource;
  alternatives: FactAlternative[];
}

export interface FactAlternative {
  value: JsonValue;
  source: FactSource;
}

/** `key` is `editorial` for what a person entered. */
export interface FactSource {
  key: string;
  name: string;
  license?: Optional<string>;
  externalId?: Optional<string>;
  release?: Optional<string>;
  url?: Optional<string>;
  note?: Optional<string>;
  observedOn?: Optional<string>;
  pinned?: Optional<boolean>;
  validUntil?: Optional<string>;
  recordedBy?: Optional<string>;
  recordedAt?: Optional<string>;
}

export interface HoursAnswer {
  id: string;
  revision: number;
  known: boolean;
  state: FactState;
  timeZone?: Optional<string>;
  holidaysKnown: boolean;
  source?: Optional<FactSource>;
  days: HoursDay[];
  /** Only when the question asked for a moment. */
  opening?: Optional<OpeningAt>;
}

export interface HoursDay {
  date: string;
  status: 'open' | 'closed' | 'unknown';
  reason: 'exception' | 'holiday' | 'special_day' | 'weekly' | 'not_covered' | 'outside_validity' | 'temporarily_closed' | 'permanently_closed';
  intervals: HoursInterval[];
  note?: Optional<string>;
}

export interface HoursInterval {
  from: string;
  until: string;
  lastAdmission?: Optional<string>;
  untilNextDay: boolean;
  lastAdmissionNextDay: boolean;
}

// The value of `opening_hours`

export type Weekday = 'mo' | 'tu' | 'we' | 'th' | 'fr' | 'sa' | 'su';

export interface Interval {
  from: string;
  until: string;
  lastAdmission?: Optional<string>;
}

/** First and last day as `MM-DD`. */
export interface Season {
  from: string;
  until: string;
}

export interface WeeklyRule {
  days: Weekday[];
  intervals: Interval[];
  season?: Optional<Season>;
}

export interface ScheduleException {
  from: string;
  until: string;
  intervals: Interval[];
  note?: Optional<string>;
}

export interface Schedule {
  weekly?: WeeklyRule[];
  exceptions?: ScheduleException[];
  publicHolidays?: Optional<'regular' | 'closed'>;
  validFrom?: Optional<string>;
  validUntil?: Optional<string>;
}

// Editing

export interface EntryInput {
  attribute: string;
  value: JsonValue;
  pinned?: boolean;
  validUntil?: Optional<string>;
  origin?: Optional<EntryOrigin>;
}

export interface EntryOrigin {
  url?: Optional<string>;
  note?: Optional<string>;
  observedOn?: Optional<string>;
}

export interface CreatePlace {
  entries: EntryInput[];
}

export interface EditPlace {
  expectedRevision: number;
  entries?: EntryInput[];
  retract?: string[];
  note?: Optional<string>;
  /** The report that this change settles. */
  report?: number;
}

export interface ChangePlaceState {
  expectedRevision: number;
  note?: Optional<string>;
}

export interface MergePlace extends ChangePlaceState {
  into: string;
}

export interface SimilarQuestion {
  name: string;
  position: Position;
  category?: Optional<string>;
  address?: Optional<Address>;
  website?: Optional<string>;
  phone?: Optional<string>;
}

export interface SimilarPlace {
  place: PlaceSummary;
  evidence: Evidence;
}

export interface Evidence {
  verdict: string;
  metres: number;
  name: number;
  reasons: string[];
}

// Inspection

export interface PlaceSources {
  entries: EntryInfo[];
  records: RecordInfo[];
  merged: PlaceSummary[];
}

export interface EntryInfo {
  id: string;
  placeId: string;
  attribute: string;
  value: JsonValue;
  source: FactSource;
  recordedRevision: number;
  retractedBy?: Optional<string>;
  retractedRevision?: Optional<number>;
}

export interface RecordInfo {
  id: number;
  placeId?: Optional<string>;
  source: string;
  sourceName: string;
  externalId: string;
  release: string;
  region: string;
  confidence?: Optional<number>;
  claims: Record<string, JsonValue>;
  linkKind?: Optional<'created' | 'matched' | 'manual'>;
  linkedBy?: Optional<string>;
  evidence?: Optional<Evidence[]>;
  missing: boolean;
}

export interface HistoryItem {
  revision: number;
  at: string;
  actor: string;
  action: string;
  note?: Optional<string>;
  changes: HistoryChange[];
}

export interface HistoryChange {
  attribute: string;
  before?: JsonValue;
  after?: JsonValue;
}

// Imports

export interface IntakeInfo {
  id: number;
  source: string;
  release: string;
  region: string;
  tool: string;
  retrievedAt: string;
  complete: boolean;
  records?: Optional<number>;
}

export type BatchStatus = 'checked' | 'blocked' | 'publishing' | 'published' | 'rejected';

export interface BatchInfo {
  id: number;
  source: string;
  release: string;
  region: string;
  retrievedAt: string;
  sealedAt: string;
  sealedBy: string;
  records: number;
  status: BatchStatus;
  findings: Finding[];
  result?: Optional<BatchResult>;
  decidedBy?: Optional<string>;
  publishedRevision?: Optional<number>;
  failure?: Optional<string>;
}

export interface Finding {
  code: string;
  severity: 'info' | 'warning' | 'blocking';
  count: number;
  detail?: Optional<string>;
}

export interface BatchResult {
  created: number;
  matched: number;
  merged: number;
  changed: number;
  unchanged: number;
  open: number;
  missing: number;
  placesChanged: number;
  seconds: number;
  /** Records of a source that only adds to places of others, when none of these is meant. */
  unlinked: number;
}

export interface ReviewInfo {
  id: number;
  kind: 'match' | 'continuity';
  record: RecordInfo;
  proposed?: Optional<Record<string, JsonValue>>;
  /** The one the record belongs to until the decision. */
  place: PlaceSummary;
  candidates: SimilarPlace[];
}

export interface ReviewList {
  open: number;
  items: ReviewInfo[];
}

export interface DecideReview {
  decision: 'link' | 'create' | 'keep' | 'dismiss';
  placeId?: Optional<string>;
  note?: Optional<string>;
}

// Reports

export type ReportTopic = 'closed' | 'opening_hours' | 'position' | 'other';

export type ReportStatus = 'open' | 'done' | 'declined';

/** What somebody noticed about a place. It changes nothing until an editor decides. */
export interface ReportInfo {
  id: number;
  /** The one that counts today, also when the reported one was merged into it. */
  place: PlaceSummary;
  topic: ReportTopic;
  text?: Optional<string>;
  reportedBy: string;
  reportedAt: string;
  /** The place changed after the report. */
  placeChanged: boolean;
  status: ReportStatus;
  /** The oldest first. */
  decisions: ReportDecision[];
}

export interface ReportDecision {
  status: ReportStatus;
  /** The answer to whoever reported it. */
  note?: Optional<string>;
  at: string;
  /** Only for editors, as the revision of the change that settled it. */
  by?: Optional<string>;
  revision?: Optional<number>;
}

export interface ReportList {
  /** All open ones that the user may see, whatever the question asked for. */
  open: number;
  items: ReportInfo[];
}

export interface CreateReport {
  topic: ReportTopic;
  /** `other` needs one. */
  text?: Optional<string>;
}

/** An open report is done or declined, and a decided one opens again. */
export interface DecideReport {
  status: ReportStatus;
  note?: Optional<string>;
}

// Regions

/** What fetches the regions. `present` within the last minutes. */
export interface ToolInfo {
  version: string;
  seenAt: string;
  present: boolean;
}

export interface RegionsAnswer {
  /** Null when none was ever there. */
  tool: ToolInfo | null;
  regions: RegionInfo[];
}

/** `available`: nothing imported. `imported`: once, and not again by itself. `current`: kept up to date. */
export type RegionState = 'available' | 'imported' | 'current' | 'waiting' | 'running' | 'attention';

export interface RegionName {
  key: string;
  /** In English. Missing when the import tool does not offer the region. */
  name?: Optional<string>;
  /** ISO 3166-1. */
  countries: string[];
  /** A part of its country, such as a state. */
  part: boolean;
}

/** A country, a state or a city. */
export interface RegionInfo extends RegionName {
  offered: boolean;
  on: boolean;
  chosenBy?: Optional<string>;
  chosenAt?: Optional<string>;
  state: RegionState;
  sources: RegionSource[];
}

export type SourceState = 'current' | 'waiting' | 'running' | 'publishing' | 'review' | 'failed';

export interface RegionSource {
  source: string;
  state: SourceState;
  /** These three are of the data that are published. */
  records?: Optional<number>;
  release?: Optional<string>;
  retrievedAt?: Optional<string>;
  /** When it will be fetched again. */
  dueAt?: Optional<string>;
  /** The one that waits for a decision. */
  batch?: Optional<number>;
  failure?: Optional<string>;
}

// Runs

/** `review`: somebody has to decide about it. `outdated`: nobody did, and a newer one is published. */
export type RunState = 'waiting' | 'running' | 'publishing' | 'published' | 'review' | 'outdated' | 'rejected' | 'failed';

/** An import the service asked for by itself. */
export interface RunInfo {
  id: number;
  source: string;
  region: RegionName;
  state: RunState;
  createdAt: string;
  startedAt?: Optional<string>;
  /** When the import tool was done with it. */
  finishedAt?: Optional<string>;
  release?: Optional<string>;
  records?: Optional<number>;
  batch?: Optional<number>;
  findings: Finding[];
  result?: Optional<BatchResult>;
  /** What the import tool left out, line by line, in English. */
  report: string[];
  failure?: Optional<string>;
}

export interface RunsAnswer {
  items: RunInfo[];
  /** The `before` of the next page. */
  next: number | null;
}

export interface UpcomingRun {
  source: string;
  region: RegionName;
  /** The earliest moment. Only one import runs at a time. */
  at: string;
}

/** What somebody can set. */
export interface ChangeSchedule {
  /** Between two imports of the same region. */
  days: number;
  paused: boolean;
  /** An import may begin between these two, by the clock of the zone. The same twice for the whole day. */
  from: string;
  until: string;
  zone: string;
}

export interface ScheduleInfo extends ChangeSchedule {
  source: string;
  /** Missing as long as it is the one of the settings. */
  changedBy?: Optional<string>;
  changedAt?: Optional<string>;
  nextAt?: Optional<string>;
}

export interface ScheduleAnswer {
  tool: ToolInfo | null;
  current: RunInfo[];
  /** The first ones of `upcomingCount`. */
  upcoming: UpcomingRun[];
  upcomingCount: number;
  sources: ScheduleInfo[];
}

/** The borders. `key` is the one of the region. */
export type RegionShapes = FeatureCollection<Polygon | MultiPolygon, { key: string }>;

// Administration

/** What somebody should look after. */
export type Concern = 'backup_missing' | 'backup_failed' | 'backup_overdue' | 'source_overdue' | 'sign_in_unavailable' | 'import_waiting' | 'import_failed' | 'import_tool_missing';

export interface StateAnswer {
  service: { version: string; startedAt: string };
  /** `migration` is the newest one that was applied. */
  database: { version: string; sizeBytes: number; migration: string };
  catalog: { revision: number; changedAt: string | null; places: number; openReviews: number; openReports: number };
  /** The last run. Null when nobody ever noted one. */
  backup: BackupInfo | null;
  /** `answers` is null without an identity provider. */
  signIn: { kind: MeAnswer['signIn']; answers: boolean | null };
  sources: SourceAge[];
  /** `refused` counts since the start of the service. */
  load: { parallel: number; running: number; refused: number };
  concerns: Concern[];
}

export interface BackupInfo {
  finishedAt: string;
  succeeded: boolean;
  sizeBytes: number | null;
  note: string | null;
  lastSuccessAt: string | null;
}

export interface SourceAge {
  source: string;
  name: string;
  region: string;
  release: string;
  retrievedAt: string;
  ageDays: number;
  overdue: boolean;
}

/** Somebody who uses the service. The numbers are of the last 30 days. */
export interface CallerInfo {
  id: string;
  name: string | null;
  kind: 'person' | 'service';
  /** At the last use. */
  permissions: Permission[];
  firstAt: string;
  lastAt: string;
  /** The last one first. */
  uses: CallerUse[];
  /** In their order, in UTC, without those on which nothing was asked. */
  days: { day: string; requests: number }[];
}

export interface CallerUse {
  way: 'web' | 'api' | 'agent';
  client: string | null;
  lastAt: string;
  requests: number;
}

/** The latest first. */
export interface ActivityAnswer {
  items: ActivityItem[];
  /** For the question about what was before. Null at the end. */
  next: string | null;
}

export interface ActivityItem {
  at: string;
  actor: string;
  /** A change of the catalog as in `HistoryItem.action`, or what happened to a report or a batch. */
  kind: string;
  note: string | null;
  place: { id: string; name: string } | null;
  revision: number | null;
  report: number | null;
  batch: number | null;
}

// Overview

export interface QualityAnswer {
  revision: number;
  places: number;
  curated: number;
  withdrawn: number;
  merged: number;
  withConflicts: number;
  openReviews: number;
  categories: CountItem[];
  operatingStatus: CountItem[];
  attributes: CountItem[];
  coverage: CoverageInfo[];
}

/** What there is, for the first page. */
export interface OverviewAnswer {
  revision: number;
  places: number;
  categories: CategoryOverview[];
}

export interface CategoryOverview {
  key: string;
  count: number;
  /** Of the best known place that has one large enough for a page. */
  image?: Optional<Image>;
}

export interface CountItem {
  key: string;
  count: number;
}

export interface CoverageInfo {
  source: string;
  region: string;
  release: string;
  records: number;
  retrievedAt: string;
  /** West, south, east and north. */
  bounds: [number, number, number, number];
}

export interface ReferenceAnswer {
  groups: CategoryGroupInfo[];
  categories: CategoryInfo[];
  features: FeatureInfo[];
  sources: SourceInfo[];
  attributes: string[];
  coverage: CoverageInfo[];
}

export interface FeatureInfo {
  key: string;
  en: string;
  de: string;
}

export interface CategoryGroupInfo {
  key: string;
  en: string;
  de: string;
  emoji: string;
  color: string;
}

export interface CategoryInfo {
  key: string;
  group: string;
  weight: number;
  en: string;
  de: string;
  emoji: string;
}

export interface SourceInfo {
  key: string;
  name: string;
  /** Missing for `editorial`. */
  license?: Optional<string>;
  licenseUrl?: Optional<string>;
  attribution?: Optional<string>;
}

export interface SignInOptions {
  /** Whether this page asks for a code or a passkey itself. Otherwise `/auth/sign-in` leads to the provider. */
  ownPage: boolean;
}

/** What the browser needs for one use of a passkey, in the JSON of WebAuthn. */
export interface PasskeyCeremony<T> {
  ceremonyId: string;
  options: T;
}

export type Permission = 'read' | 'suggest' | 'edit' | 'publish' | 'admin';

export interface MeAnswer {
  /** Tells apart people of the same name. */
  id: string;
  name: string;
  permissions: Permission[];
  signIn: 'development' | 'oidc';
  /** Whether this session can set up a passkey here. */
  passkeys: boolean;
  map: MapSettings;
  /** Where agents reach their endpoint. Missing when it is not configured. */
  agentAddress?: Optional<string>;
  /** Where people and their permissions are managed. Only for administrators, and missing when it is not configured. */
  peopleAddress?: Optional<string>;
  /** Whether the identity provider says who has access. Only for administrators. */
  hasDirectory: boolean;
}

/** Who has access, as the identity provider says it. */
export interface DirectoryAnswer {
  groups: { name: string; hasPermissions: boolean }[];
  /** Who is in one of the groups, also through another group. */
  members: { id: string; name: string; kind: CallerInfo['kind'] }[];
  /** What people connected with the catalog, such as an assistant. The newest first. */
  connections: Connection[];
}

export interface Connection {
  id: string;
  /** The `id` of a caller or a member. */
  caller: string;
  /** Null when neither the provider nor a request named it. */
  client: string | null;
  createdAt: string;
  /** Null when it was not used, or not in the last 90 days. */
  lastAt: string | null;
}

/** Where the street map is from. */
export interface MapSettings {
  /** A TileJSON with vector tiles in the schema of OpenMapTiles. */
  tilesUrl: string;
  /** The letters of its names, with `{fontstack}` and `{range}`. */
  glyphsUrl: string;
}
