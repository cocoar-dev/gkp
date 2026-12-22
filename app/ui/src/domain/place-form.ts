import type { Address, EntryInput, EntryOrigin, Image, JsonValue, LocalizedText, OperatingStatus, PlaceProfile } from '../api/contracts';
import { ATTRIBUTES, REQUIRED, type Attribute, canonical, webLink } from './attributes';
import { type SchedulePlan, isComplete, toPlan, toSchedule } from './schedule';

/** The fields of the form, named like the attributes they become. */
export interface PlaceForm {
  name: string;
  /** One per line. */
  aliases: string;
  category: string | null;
  /** The chosen ones, with what is to say about each of them. */
  features: ({ key: string } & Record<keyof LocalizedText, string>)[];
  operating_status: OperatingStatus;
  position: { lat: number | null; lon: number | null };
  address: Record<keyof Address, string>;
  opening_hours: SchedulePlan;
  website: string;
  phone: string;
  email: string;
  visit_minutes: number | null;
  short_description: Record<keyof LocalizedText, string>;
  description: string;
  /** Only what a person can say. The size and the small version come with an import. */
  image: Record<Exclude<keyof Image, 'smallUrl' | 'width' | 'height'>, string>;
}

/** How the values of one save were found out. Applies to all of them. */
export interface EntryOptions {
  url: string;
  note: string;
  observedOn: string | null;
  pinned: boolean;
  validUntil: string | null;
}

export function toForm(place?: PlaceProfile | null): PlaceForm {
  return {
    name: place?.name ?? '',
    aliases: (place?.aliases ?? []).join('\n'),
    category: place?.category ?? null,
    features: (place?.features ?? []).map(({ key, note }) => ({ key, de: note?.de ?? '', en: note?.en ?? '' })),
    operating_status: place?.operatingStatus ?? 'unknown',
    position: { lat: place?.position.lat ?? null, lon: place?.position.lon ?? null },
    address: {
      street: place?.address?.street ?? '',
      postcode: place?.address?.postcode ?? '',
      locality: place?.address?.locality ?? '',
      region: place?.address?.region ?? '',
      country: place?.address?.country ?? '',
    },
    opening_hours: toPlan(place?.openingHours),
    website: place?.website ?? '',
    phone: place?.phone ?? '',
    email: place?.email ?? '',
    visit_minutes: place?.visitMinutes ?? null,
    short_description: { de: place?.shortDescription?.de ?? '', en: place?.shortDescription?.en ?? '' },
    description: place?.description ?? '',
    image: {
      url: place?.image?.url ?? '',
      page: place?.image?.page ?? '',
      author: place?.image?.author ?? '',
      license: place?.image?.license ?? '',
      licenseUrl: place?.image?.licenseUrl ?? '',
    },
  };
}

/** Only the parts that have a text. */
function filled(parts: Record<string, string>): JsonValue {
  const known = Object.entries(parts).map(([part, text]) => [part, text.trim()]).filter(([, text]) => text);
  return known.length ? Object.fromEntries(known) : null;
}

/** The value as the API takes it. Null when nothing is entered. */
export function valueOf(form: PlaceForm, attribute: Attribute): JsonValue {
  switch (attribute) {
    case 'aliases': {
      const names = form.aliases.split('\n').map((name) => name.trim()).filter(Boolean);
      return names.length ? names : null;
    }
    case 'features': {
      const features = form.features.map(({ key, de, en }) => ({ key, note: filled({ de, en }) }));
      // Whoever takes one back and chooses it again has changed nothing.
      return features.length ? features.sort((a, b) => a.key.localeCompare(b.key)) : null;
    }
    case 'position': {
      const { lat, lon } = form.position;
      return lat === null || lon === null ? null : { lat, lon };
    }
    case 'address':
      return filled({ ...form.address, country: form.address.country.toUpperCase() });
    case 'short_description':
    case 'image':
      return filled(form[attribute]);
    case 'opening_hours':
      return toSchedule(form.opening_hours) as JsonValue;
    case 'operating_status':
      return form.operating_status === 'unknown' ? null : form.operating_status;
    case 'category':
    case 'visit_minutes':
      return form[attribute];
    default:
      return form[attribute].trim() || null;
  }
}

export function changedAttributes(form: PlaceForm, base: PlaceForm): Attribute[] {
  return ATTRIBUTES.filter((attribute) => canonical(valueOf(form, attribute)) !== canonical(valueOf(base, attribute)));
}

export type FormProblem = 'required' | 'invalid' | 'only_replace';

/** Problems the form can see itself. The platform checks everything again. */
export function findProblems(form: PlaceForm, base: PlaceForm, place?: PlaceProfile | null): Partial<Record<Attribute, FormProblem>> {
  const problems: Partial<Record<Attribute, FormProblem>> = {};
  for (const attribute of changedAttributes(form, base)) {
    // The claim of a source can be overruled, but nobody can make the source say nothing.
    if (valueOf(form, attribute) === null && place?.facts[attribute]?.source.key !== 'editorial') problems[attribute] = 'only_replace';
  }
  for (const attribute of REQUIRED) if (valueOf(form, attribute) === null) problems[attribute] = 'required';
  if (form.website.trim() && !webLink(form.website.trim())) problems.website = 'invalid';
  if (!/^([a-z]{2})?$/i.test(form.address.country.trim())) problems.address = 'invalid';
  const { url, page, license, licenseUrl } = form.image;
  const links = [url, page, ...(licenseUrl.trim() ? [licenseUrl] : [])];
  if (valueOf(form, 'image') !== null && !(license.trim() && links.every((link) => webLink(link.trim())))) problems.image = 'invalid';
  if (!isComplete(form.opening_hours)) problems.opening_hours = 'invalid';
  return problems;
}

export function toOrigin(options: Pick<EntryOptions, 'url' | 'note' | 'observedOn'>): EntryOrigin | null {
  const origin = { url: options.url.trim() || null, note: options.note.trim() || null, observedOn: options.observedOn };
  return origin.url || origin.note || origin.observedOn ? origin : null;
}

/** What has to be sent: new values as entries, cleared ones as entries to retract. */
export function toChange(form: PlaceForm, base: PlaceForm, options: EntryOptions): { entries: EntryInput[]; retract: string[] } {
  const changed = changedAttributes(form, base);
  const origin = toOrigin(options);
  const entry = (attribute: Attribute): EntryInput => ({
    attribute,
    value: valueOf(form, attribute),
    pinned: options.pinned,
    validUntil: options.validUntil,
    origin,
  });
  return {
    entries: changed.filter((attribute) => valueOf(form, attribute) !== null).map(entry),
    retract: changed.filter((attribute) => valueOf(form, attribute) === null),
  };
}

/** Somebody else changed the place: takes over the new values, except where this form was edited. */
export function rebase(form: PlaceForm, base: PlaceForm, next: PlaceForm): PlaceForm {
  const mine = Object.fromEntries(changedAttributes(form, base).map((attribute) => [attribute, form[attribute]]));
  return { ...structuredClone(next), ...mine };
}
