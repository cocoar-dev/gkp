import type { Address, JsonValue, LocalizedText, Position } from '../api/contracts';

/** In the order a person reads them. */
export const ATTRIBUTES = [
  'name',
  'aliases',
  'category',
  'features',
  'operating_status',
  'position',
  'address',
  'opening_hours',
  'website',
  'phone',
  'email',
  'visit_minutes',
  'short_description',
  'description',
  'image',
] as const;

export type Attribute = (typeof ATTRIBUTES)[number];

/** A place cannot exist without them. */
export const REQUIRED: readonly Attribute[] = ['name', 'category', 'position'];

export function isAttribute(name: string): name is Attribute {
  return (ATTRIBUTES as readonly string[]).includes(name);
}

/** Sorts by the order above. What this version of the UI does not know goes last. */
export function inOrder(names: string[]): string[] {
  const rank = (name: string) => (isAttribute(name) ? ATTRIBUTES.indexOf(name) : ATTRIBUTES.length);
  return [...names].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b));
}

export function addressLine(address: Address | null | undefined): string {
  const town = [address?.postcode, address?.locality].filter(Boolean).join(' ');
  return [address?.street, town, address?.region, address?.country].filter(Boolean).join(', ');
}

/** In the language of the reader, else in the one that is known. */
export function inLanguage(text: LocalizedText | null | undefined, language: keyof LocalizedText): string | null {
  return text?.[language] || text?.de || text?.en || null;
}

export function positionText({ lat, lon }: Position): string {
  return `${lat.toFixed(5)}, ${lon.toFixed(5)}`;
}

/** Only links of the web. Imported text must not become another kind of link. */
export function webLink(value: unknown): string | null {
  if (typeof value !== 'string' || !URL.canParse(value)) return null;
  const url = new URL(value);
  return url.protocol === 'https:' || url.protocol === 'http:' ? url.href : null;
}

/** The same text for the same value, whatever the order of its properties. */
export function canonical(value: JsonValue | undefined): string {
  return JSON.stringify(value ?? null, (_, part: unknown) =>
    part && typeof part === 'object' && !Array.isArray(part)
      ? Object.fromEntries(
          Object.entries(part)
            .filter(([, v]) => v !== null && v !== undefined)
            .sort(([a], [b]) => a.localeCompare(b)),
        )
      : part,
  );
}
