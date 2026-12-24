import type { BatchInfo, CallerInfo, DirectoryAnswer, EntryInfo, Evidence, HistoryItem, IntakeInfo, JsonValue, Permission, RecordInfo, ReportInfo, ReviewInfo, Schedule } from '../src/api/contracts';
import { now } from './now';

// Invented places for developing without a platform. None of them exists.

export interface MockPlace {
  id: string;
  revision: number;
  withdrawn: boolean;
  mergedInto: string | null;
  entries: EntryInfo[];
  /** What the sources said when a person entered a value, by the entry. */
  known: Map<string, string[]>;
  records: RecordInfo[];
  history: HistoryItem[];
}

export const uuid = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

export const sources = [
  { key: 'overture', name: 'Overture Maps Places', license: 'CDLA-Permissive-2.0', licenseUrl: 'https://docs.overturemaps.org/attribution/', attribution: 'Overture Maps Foundation, overturemaps.org' },
  { key: 'osm', name: 'OpenStreetMap', license: 'ODbL-1.0', licenseUrl: 'https://www.openstreetmap.org/copyright', attribution: '© OpenStreetMap contributors' },
  { key: 'wikidata', name: 'Wikidata', license: 'CC0-1.0', licenseUrl: 'https://creativecommons.org/publicdomain/zero/1.0/', attribution: 'Wikidata' },
];

/** West, south, east and north of the only imported region. */
export const imported = [16.18, 48.12, 16.55, 48.32] as const;

const releases: Record<string, string> = { overture: '2026-11-19.0', osm: '2026-09-25', wikidata: '2026-12-02' };
let nextRecord = 1;

export function record(source: string, claims: Record<string, JsonValue>, placeId: string | null, extra: Partial<RecordInfo> = {}): RecordInfo {
  const id = nextRecord++;
  return {
    id,
    placeId,
    source,
    sourceName: sources.find((s) => s.key === source)!.name,
    externalId: `${source}-${String(id).padStart(6, '0')}`,
    release: releases[source]!,
    region: 'sample-city',
    confidence: 0.92,
    claims,
    linkKind: placeId ? 'created' : null,
    linkedBy: null,
    evidence: null,
    missing: false,
    ...extra,
  };
}

const daily = (from: string, until: string, lastAdmission?: string): Schedule => ({
  weekly: [{ days: ['mo', 'tu', 'we', 'th', 'fr', 'sa', 'su'], intervals: [{ from, until, ...(lastAdmission ? { lastAdmission } : {}) }] }],
  publicHolidays: 'regular',
});

const museumHours: Schedule = {
  weekly: [
    { days: ['tu', 'we', 'fr', 'sa', 'su'], intervals: [{ from: '10:00', until: '18:00', lastAdmission: '17:15' }] },
    { days: ['th'], intervals: [{ from: '10:00', until: '21:00', lastAdmission: '20:15' }] },
    { days: ['mo'], intervals: [] },
  ],
  exceptions: [{ from: '2026-12-24', until: '2026-12-25', intervals: [], note: 'Closed for the holidays' }],
  publicHolidays: 'regular',
};

const winterHours: Schedule = {
  ...museumHours,
  weekly: [
    { days: ['mo'], intervals: [] },
    { days: ['tu', 'we', 'th', 'fr', 'sa', 'su'], intervals: [{ from: '10:00', until: '17:00', lastAdmission: '16:15' }] },
  ],
  validFrom: '2026-11-01',
  validUntil: '2027-03-31',
};

const cafeHours: Schedule = {
  weekly: [
    { days: ['mo', 'tu', 'we', 'th', 'fr'], intervals: [{ from: '07:30', until: '12:00' }, { from: '13:00', until: '19:00' }] },
    { days: ['sa'], intervals: [{ from: '08:00', until: '14:00' }] },
  ],
  publicHolidays: 'regular',
};

const barHours: Schedule = {
  weekly: [
    { days: ['we', 'th'], intervals: [{ from: '18:00', until: '24:00' }] },
    { days: ['fr', 'sa'], intervals: [{ from: '18:00', until: '02:00', lastAdmission: '01:30' }] },
    { days: ['mo', 'tu', 'su'], intervals: [] },
  ],
  publicHolidays: 'regular',
};

type Row = [name: string, category: string, lat: number, lon: number, street: string | null, extra?: Record<string, JsonValue>];

const rows: Row[] = [
  ['Museum am Lindenplatz', 'museum', 48.2052, 16.3601, 'Lindenplatz 1', { opening_hours: museumHours as JsonValue, website: 'https://museum-lindenplatz.example/', phone: '+43 1 5550101', visit_minutes: 120, description: 'Paintings and drawings from five centuries in a former granary.' }],
  ['Galerie Blaues Tor', 'gallery', 48.2087, 16.3554, 'Torgasse 12', { opening_hours: daily('11:00', '19:00') as JsonValue }],
  ['Café Morgenrot', 'cafe', 48.2101, 16.3652, 'Bäckersteig 4', { opening_hours: cafeHours as JsonValue, website: 'https://cafe-morgenrot.example/', phone: '+43 1 5550102' }],
  ['Rosenpark', 'park', 48.2149, 16.3588, 'Rosenallee', {}],
  ['Gasthaus Zur Alten Mühle', 'restaurant', 48.2023, 16.3689, 'Mühlgasse 7', { phone: '+43 1 5550103' }],
  ['Theater im Hof', 'theatre', 48.2074, 16.3712, 'Hofzeile 3', { website: 'https://theater-im-hof.example/' }],
  ['Turm der Winde', 'monument', 48.2115, 16.3735, 'Windplatz', {}],
  ['Hotel Silberlinde', 'hotel', 48.2005, 16.3632, 'Silbergasse 20', { opening_hours: daily('00:00', '24:00') as JsonValue, email: 'desk@silberlinde.example' }],
  ['Markt an der Brücke', 'market', 48.1989, 16.3571, 'Brückenstraße 1', { opening_hours: { weekly: [{ days: ['fr', 'sa'], intervals: [{ from: '06:00', until: '14:00' }] }], publicHolidays: 'regular' } }],
  ['Bar Nachtfalter', 'bar', 48.2062, 16.3768, 'Faltergasse 9', { opening_hours: barHours as JsonValue, features: [{ key: 'speakeasy', note: { de: 'Tür im Innenhof', en: 'door in the courtyard' } }] }],
  ['Kirche St. Aurelia', 'place_of_worship', 48.2129, 16.3681, 'Aureliaplatz 2', {}],
  ['Hallenbad Nordwind', 'swimming', 48.2203, 16.3622, 'Badgasse 5', { opening_hours: daily('08:00', '21:00', '20:00') as JsonValue }],
  ['Kino Lichtspiel', 'cinema', 48.2036, 16.3527, 'Lichtgasse 14', {}],
  ['Stadtbibliothek Süd', 'library', 48.1957, 16.3664, 'Leseweg 3', {}],
  ['Bahnhof Weststern', 'station', 48.1972, 16.3398, 'Westplatz 1', {}],
  ['Zoo am Waldrand', 'zoo', 48.1836, 16.3057, 'Waldrandweg 1', { opening_hours: daily('09:00', '16:30', '16:00') as JsonValue, visit_minutes: 240 }],
  ['Bistro Kleeblatt', 'restaurant', 48.2141, 16.3507, 'Kleegasse 8', {}],
  ['Eissalon Polar', 'cafe', 48.2091, 16.3809, 'Polarweg 2', {}],
  ['Kaufhaus Merkurhof', 'shopping_mall', 48.2013, 16.3491, 'Merkurhof 1', {}],
  ['Apotheke Zum Kranich', 'pharmacy', 48.2068, 16.3485, 'Kranichgasse 6', {}],
  ['Schlossgarten Belaria', 'park', 48.1908, 16.3786, 'Belariastraße 30', { opening_hours: daily('07:00', '17:30') as JsonValue }],
  ['Imbiss Zwiebelring', 'fast_food', 48.2172, 16.3757, 'Ringweg 11', {}],
  ['Konzerthaus Harmonie', 'music_venue', 48.1999, 16.3758, 'Harmonieplatz 1', {}],
  // Nothing but a name is known, so its position is doubtful.
  ['Spielplatz Drachennest', 'playground', 48.2186, 16.3489, null, {}],
];

function place(n: number, records: RecordInfo[]): MockPlace {
  const claims = records[0]!.claims;
  return {
    id: uuid(n),
    revision: 1,
    withdrawn: false,
    mergedInto: null,
    entries: [],
    known: new Map(),
    records,
    history: [
      {
        revision: 1,
        at: '2026-12-02T08:15:00Z',
        actor: 'import',
        action: 'import',
        note: null,
        changes: Object.entries(claims).map(([attribute, after]) => ({ attribute, after })),
      },
    ],
  };
}

export const places: MockPlace[] = rows.map(([name, category, lat, lon, street, extra], i) =>
  place(i + 1, [
    record('overture', { name, category, position: { lat, lon }, address: { ...(street && { street }), postcode: '1000', locality: 'Musterstadt', country: 'AT' }, operating_status: 'operational', ...extra }, uuid(i + 1)),
  ]),
);

export const editorName = 'Alex Example';

/** Who the server takes the browser for, by its cookie `mock-user`. */
export const users: Record<string, { name: string; permissions: Permission[] }> = {
  editor: { name: editorName, permissions: ['read', 'suggest', 'edit', 'publish', 'admin'] },
  carer: { name: 'Sam Probe', permissions: ['read', 'suggest', 'edit'] },
  reporter: { name: 'Kim Beispiel', permissions: ['read', 'suggest'] },
  reader: { name: 'Robin Muster', permissions: ['read'] },
};

export function enter(target: MockPlace, attribute: string, value: JsonValue, revision: number, source: Partial<EntryInfo['source']> = {}, seen?: JsonValue[]): void {
  const entry: EntryInfo = {
    id: crypto.randomUUID(),
    placeId: target.id,
    attribute,
    value,
    source: { key: 'editorial', name: 'Editorial', recordedBy: editorName, recordedAt: '2026-12-10T14:20:00Z', ...source },
    recordedRevision: revision,
    retractedBy: null,
    retractedRevision: null,
  };
  target.entries.push(entry);
  const current = target.records.flatMap((r) => (attribute in r.claims ? [r.claims[attribute]!] : []));
  target.known.set(entry.id, (seen ?? current).map((v) => JSON.stringify(v)));
}

// Museum: a person entered hours and a phone number, and a source contradicts both later. A second source knows it, too.
const museum = places[0]!;
museum.records.push(
  record('osm', { name: 'Lindenmuseum', category: 'museum', position: { lat: 48.20524, lon: 16.36018 }, website: 'https://museum-lindenplatz.example/', aliases: ['Lindenmuseum', 'Linden Museum'] }, museum.id, {
    linkKind: 'matched',
    confidence: null,
    evidence: [{ verdict: 'same', metres: 7, name: 0.91, reasons: ['same_website', 'same_kind'] }],
  }),
);
// The third one only adds to places that others know.
const known: [n: number, picture: string, de: string, en: string, articles: number][] = [
  [1, 'museum', 'Kunstmuseum in Musterstadt', 'art museum in Musterstadt', 12],
  [2, 'gallery', 'Galerie für junge Kunst', 'gallery of young art', 1],
  [3, 'cafe', 'Café mit Frühstück ab halb acht', 'café with breakfast from half past seven', 0],
  [4, 'park', 'Park mit alten Rosensorten', 'park with old kinds of roses', 3],
  [5, 'restaurant', 'Gasthaus in einer alten Wassermühle', 'restaurant in an old watermill', 1],
  [6, 'theatre', 'Theater in einem Innenhof', 'theatre in a courtyard', 4],
  [7, 'monument', 'Aussichtsturm auf einem Hügel', 'lookout tower on a hill', 6],
  [9, 'market', 'Wochenmarkt am Fluss', 'weekly market at the river', 2],
  [10, 'bar', 'Bar in einem Hinterhof', 'bar in a backyard', 0],
  [11, 'place_of_worship', 'Kirche mit Aussicht vom Turm', 'church with a view from its tower', 5],
];
for (const [n, picture, de, en, articles] of known) {
  const { id, records } = places[n - 1]!;
  const { name, position } = records[0]!.claims;
  const image = { url: `https://pictures.example/${picture}.webp`, page: `https://commons.example/wiki/File:${picture}.webp`, author: 'Erika Muster', license: 'CC BY-SA 4.0', licenseUrl: 'https://creativecommons.org/licenses/by-sa/4.0/' };
  records.push(record('wikidata', { name: name!, position: position!, short_description: { de, en }, image, source_articles: articles }, id, { linkKind: 'matched', confidence: null }));
}
enter(museum, 'phone', '+43 1 5550199', 5, { url: 'https://museum-lindenplatz.example/contact', observedOn: '2026-12-09' }, []);
enter(museum, 'opening_hours', winterHours as JsonValue, 5, { url: 'https://museum-lindenplatz.example/visit', note: 'Winter hours on the notice at the entrance', observedOn: '2026-12-09' }, []);
museum.revision = 5;
museum.history.unshift({
  revision: 5,
  at: '2026-12-10T14:20:00Z',
  actor: editorName,
  action: 'edit',
  note: 'Checked on site',
  changes: [{ attribute: 'phone', before: '+43 1 5550101', after: '+43 1 5550199' }],
});

// Restaurant: temporarily closed, entered to stay until it is retracted.
enter(places[4]!, 'operating_status', 'temporarily_closed', 6, { note: 'Renovation until spring', pinned: true });
places[4]!.revision = 6;
places[12]!.records[0]!.claims.operating_status = 'permanently_closed';
places[16]!.records[0]!.missing = true;

// The former name of the café was a place of its own.
const former = place(90, [record('osm', { name: 'Kaffeehaus Morgenrot', category: 'cafe', position: { lat: 48.21012, lon: 16.36531 } }, uuid(90))]);
former.mergedInto = places[2]!.id;
places.push(former);

const withdrawn = place(91, [record('overture', { name: 'Testeintrag Musterfirma', category: 'other', position: { lat: 48.2044, lon: 16.3661 } }, uuid(91))]);
withdrawn.withdrawn = true;
places.push(withdrawn);

/** Was chosen while two places were merged that are separate again. */
export const ambiguous = { id: uuid(92), candidates: [places[6]!.id, places[10]!.id] };

const evidence = (metres: number, name: number, ...reasons: string[]): Evidence => ({ verdict: 'uncertain', metres, name, reasons });

export interface MockReview extends Omit<ReviewInfo, 'candidates' | 'place'> {
  placeId: string;
  candidateIds: { id: string; evidence: Evidence }[];
}

/** What a source knows and nobody has compared yet is a place of its own. */
const doubles = [
  record('osm', { name: 'Mühlenwirt', category: 'restaurant', position: { lat: 48.20238, lon: 16.36912 }, address: { street: 'Mühlgasse 9', locality: 'Musterstadt' }, phone: '+43 1 5550144' }, uuid(93)),
  record('osm', { name: 'Hof-Theater', category: 'theatre', position: { lat: 48.20731, lon: 16.37135 }, website: 'https://theater-im-hof.example/programm' }, uuid(94)),
] as const;
places.push(place(93, [doubles[0]]), place(94, [doubles[1]]));

export const reviews: MockReview[] = [
  {
    id: 1,
    kind: 'match',
    record: doubles[0],
    placeId: uuid(93),
    candidateIds: [
      { id: uuid(5), evidence: evidence(19, 0.58, 'other_phone', 'other_address', 'same_kind') },
      { id: uuid(17), evidence: evidence(1890, 0.31, 'same_kind') },
    ],
  },
  {
    id: 2,
    kind: 'match',
    record: doubles[1],
    placeId: uuid(94),
    candidateIds: [{ id: uuid(6), evidence: evidence(17, 0.74, 'same_kind') }],
  },
  {
    id: 3,
    kind: 'continuity',
    record: record('overture', { name: 'Bistro Kleeblatt', category: 'restaurant', position: { lat: 48.2141, lon: 16.3507 }, address: { street: 'Kleegasse 8', locality: 'Musterstadt' } }, uuid(17), { linkKind: 'matched' }),
    proposed: { name: 'Ramen Kohaku', category: 'restaurant', position: { lat: 48.2141, lon: 16.3507 }, address: { street: 'Kleegasse 8', locality: 'Musterstadt' }, website: 'https://ramen-kohaku.example/' },
    placeId: uuid(17),
    candidateIds: [],
  },
];

export type MockReport = Omit<ReportInfo, 'place' | 'placeChanged'> & { placeId: string; placeRevision: number };

const hoursAgo = (hours: number) => new Date(now().getTime() - hours * 3_600_000).toISOString();

export const reports: MockReport[] = [
  { id: 4, placeId: uuid(9), placeRevision: 1, topic: 'opening_hours', text: 'A sign at the entrance says: over the holidays only from 8:00.', reportedBy: 'Kim Beispiel', reportedAt: hoursAgo(2), status: 'open', decisions: [] },
  { id: 3, placeId: uuid(7), placeRevision: 1, topic: 'other', text: 'The stairs are closed at the moment.', reportedBy: 'Sam Probe', reportedAt: hoursAgo(20), status: 'open', decisions: [] },
  { id: 2, placeId: uuid(17), placeRevision: 1, topic: 'closed', reportedBy: 'Kim Beispiel', reportedAt: hoursAgo(30), status: 'open', decisions: [] },
  {
    id: 1, placeId: uuid(11), placeRevision: 1, topic: 'position', text: 'The marker is on the car park.', reportedBy: 'Kim Beispiel', reportedAt: hoursAgo(120),
    status: 'declined', decisions: [{ status: 'declined', note: 'The entrance really is there, behind the car park.', at: hoursAgo(96), by: editorName }],
  },
];

export const intake: IntakeInfo[] = [
  { id: 41, source: 'overture', release: '2026-12-17.0', region: 'sample-city', tool: 'gkp-import 1.0', retrievedAt: '2026-12-21T06:30:00Z', complete: true, records: 26 },
  { id: 42, source: 'osm', release: '2026-12-20', region: 'sample-city', tool: 'gkp-import 1.0', retrievedAt: '2026-12-22T05:10:00Z', complete: false, records: null },
];

export const batches: BatchInfo[] = [
  {
    id: 13, source: 'osm', release: '2026-12-15', region: 'sample-city', retrievedAt: '2026-12-15T05:00:00Z', sealedAt: '2026-12-15T07:40:00Z', sealedBy: editorName, records: 9,
    status: 'blocked', findings: [
      { code: 'many_missing', severity: 'blocking', count: 17, detail: '65 % of the records of the region are missing' },
      { code: 'unknown_category', severity: 'info', count: 2, detail: null },
    ], result: null,
  },
  {
    id: 12, source: 'overture', release: '2026-12-10.0', region: 'sample-city', retrievedAt: '2026-12-11T06:00:00Z', sealedAt: '2026-12-11T08:05:00Z', sealedBy: editorName, records: 25,
    status: 'checked', findings: [{ code: 'invalid_value', severity: 'warning', count: 3, detail: 'website' }], result: null,
  },
  {
    id: 11, source: 'overture', release: '2026-11-19.0', region: 'sample-city', retrievedAt: '2026-12-02T06:00:00Z', sealedAt: '2026-12-02T08:00:00Z', sealedBy: editorName, records: 24,
    status: 'published', findings: [], result: { created: 24, matched: 0, merged: 0, changed: 0, unchanged: 0, open: 0, missing: 0, placesChanged: 24, seconds: 1.4, unlinked: 0 }, decidedBy: editorName, publishedRevision: 1,
  },
  {
    id: 10, source: 'overture', release: '2026-10-22.0', region: 'sample-city', retrievedAt: '2026-11-20T06:00:00Z', sealedAt: '2026-11-20T08:00:00Z', sealedBy: editorName, records: 3,
    status: 'rejected', findings: [], result: null, decidedBy: editorName,
  },
];

const daysAgo = (days: number) => new Date(now().getTime() - days * 86_400_000).toISOString();
const used = (requests: number[]) => requests.map((count, i) => ({ day: daysAgo(requests.length - 1 - i).slice(0, 10), requests: count })).filter((day) => day.requests);

/** Who has access, as an identity provider would say it. One of the people was never here. */
export const directory: DirectoryAnswer = {
  groups: [{ name: 'Ortskatalog Pflege', hasPermissions: true }, { name: 'Ortskatalog Tester', hasPermissions: true }, { name: 'Verteiler', hasPermissions: false }],
  members: [
    { id: 'd4', name: 'Alex Muster', kind: 'person' }, { id: 'c3', name: 'Kim Beispiel', kind: 'person' }, { id: 'b2', name: 'Sam Probe', kind: 'person' },
    { id: 'timetable-service', name: 'timetable-service', kind: 'service' },
  ],
  connections: [
    { id: '0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c11', caller: 'a1', client: 'code-assistant', createdAt: daysAgo(9), lastAt: hoursAgo(5) },
    { id: '0b6f1c0e-5d0a-4d0e-9a57-2f2f0f6f4c12', caller: 'c3', client: 'https://assistant.example/oauth/client.json', createdAt: daysAgo(4), lastAt: null },
  ],
};

export const callers: CallerInfo[] = [
  {
    id: 'a1', name: editorName, kind: 'person', permissions: ['read', 'suggest', 'edit', 'publish', 'admin'], firstAt: daysAgo(28), lastAt: hoursAgo(0),
    uses: [{ way: 'web', client: null, lastAt: hoursAgo(0), requests: 1184 }, { way: 'agent', client: 'code-assistant', lastAt: hoursAgo(5), requests: 37 }],
    days: used([40, 62, 0, 0, 51, 88, 120, 34, 0, 0, 18, 45, 77, 93, 60, 0, 0, 22, 84, 101, 66, 39, 0, 0, 58, 47, 72, 44]),
  },
  {
    id: 'b2', name: 'Sam Probe', kind: 'person', permissions: ['read', 'suggest', 'edit'], firstAt: daysAgo(20), lastAt: hoursAgo(20),
    uses: [{ way: 'web', client: null, lastAt: hoursAgo(20), requests: 212 }], days: used([30, 0, 0, 0, 41, 0, 0, 0, 0, 66, 0, 0, 0, 0, 0, 0, 0, 0, 0, 75, 0]),
  },
  {
    id: 'c3', name: 'Kim Beispiel', kind: 'person', permissions: ['read', 'suggest'], firstAt: daysAgo(6), lastAt: hoursAgo(2),
    uses: [{ way: 'web', client: null, lastAt: hoursAgo(2), requests: 58 }], days: used([12, 0, 9, 0, 0, 37]),
  },
  {
    id: 'timetable-service', name: null, kind: 'service', permissions: ['read'], firstAt: daysAgo(12), lastAt: hoursAgo(0.1),
    uses: [{ way: 'api', client: 'timetable-service', lastAt: hoursAgo(0.1), requests: 9640 }], days: used([610, 820, 790, 805, 840, 770, 760, 830, 815, 850, 900, 850]),
  },
];
