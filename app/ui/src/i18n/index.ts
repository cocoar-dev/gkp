import { createCoarLocalization, IntlLocaleDataSource, useLocalization } from '@cocoar/vue-localization';
import { computed } from 'vue';
import type { Weekday } from '../api/contracts';
import { since } from '../domain/days';
import { de } from './de';
import { en } from './en';

export type Language = 'de' | 'en';

type Leaves<T, P extends string = ''> = { [K in keyof T & string]: T[K] extends string ? `${P}${K}` : Leaves<T[K], `${P}${K}.`> }[keyof T & string];
export type TextKey = Leaves<typeof de>;
type CountKey = TextKey extends infer K ? (K extends `${infer Base}.other` ? Base : never) : never;

const STORED = 'gkp.language';

/** Opening hours have the 24-hour clock in both languages. Plain English would write other times with AM and PM, and the month before the day. */
const localeOf = (language: string) => (language === 'en' ? 'en-GB' : language);

function preferred(): Language {
  const stored = localStorage.getItem(STORED);
  if (stored === 'de' || stored === 'en') return stored;
  return navigator.languages.find((l) => /^(de|en)\b/.test(l))?.startsWith('de') ? 'de' : 'en';
}

export function createLocalization() {
  const language = preferred();
  document.documentElement.lang = language;
  const plugin = createCoarLocalization({ defaultLanguage: language });
  // The components of the design system write dates and times themselves, such as a date field.
  const formats = new IntlLocaleDataSource();
  plugin.service.addLocaleDataSource({ load: (language) => formats.load(localeOf(language)) });
  plugin.service.i18nStore.setTranslations('de', de);
  plugin.service.i18nStore.setTranslations('en', en);
  return plugin;
}

/** Texts and formats in the language of the user. */
export function useText() {
  const service = useLocalization()!;
  const language = computed(() => service.language.value as Language);
  const locale = computed(() => localeOf(language.value));
  const format = (options: Intl.DateTimeFormatOptions) => computed(() => new Intl.DateTimeFormat(locale.value, options));
  // A date without a time belongs to no time zone.
  const dayFormat = format({ day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
  const weekdayFormat = format({ weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' });
  const weekdayName = format({ weekday: 'short', timeZone: 'UTC' });
  const momentFormat = format({ dateStyle: 'medium', timeStyle: 'short' });
  const dateFormat = format({ dateStyle: 'medium' });
  const timeFormat = format({ timeStyle: 'short' });
  const longFormat = format({ dateStyle: 'full' });
  const relativeFormat = computed(() => new Intl.RelativeTimeFormat(language.value, { numeric: 'auto' }));
  const numberFormat = computed(() => new Intl.NumberFormat(language.value));
  const percentFormat = computed(() => new Intl.NumberFormat(language.value, { style: 'percent' }));
  const plural = computed(() => new Intl.PluralRules(language.value));

  const t = (key: TextKey, params?: Record<string, string | number>): string => service.t(key, params);
  const number = (value: number) => numberFormat.value.format(value);
  const date = (time: string) => dateFormat.value.format(new Date(time));
  const sizes = computed(() => (['megabyte', 'gigabyte'] as const).map((unit) => new Intl.NumberFormat(language.value, { style: 'unit', unit, maximumSignificantDigits: 3 })));

  return {
    language,
    t,
    /** A text for a name the platform chose. Shows the name itself when this version does not know it. */
    named: (group: string, name: string): string => service.t(`${group}.${name}`, undefined, name),
    counted: (key: CountKey, count: number): string => t(`${key}.${plural.value.select(count) === 'one' ? 'one' : 'other'}` as TextKey, { count: number(count) }),
    number,
    percent: (share: number) => percentFormat.value.format(share),
    distance: (metres: number) => (metres < 995 ? `${number(Math.round(metres / 10) * 10 || Math.round(metres))} m` : `${number(Math.round(metres / 100) / 10)} km`),
    day: (date: string) => dayFormat.value.format(new Date(`${date.slice(0, 10)}T00:00:00Z`)),
    dayOfWeek: (date: string) => weekdayFormat.value.format(new Date(`${date}T00:00:00Z`)),
    // 5 January 2026 was a Monday.
    weekday: (day: Weekday) => weekdayName.value.format(Date.UTC(2026, 0, 5 + ['mo', 'tu', 'we', 'th', 'fr', 'sa', 'su'].indexOf(day))),
    monthDay: (day: string) => new Intl.DateTimeFormat(locale.value, { day: 'numeric', month: 'short', timeZone: 'UTC' }).format(new Date(`2024-${day}T00:00:00Z`)),
    /** The day of a moment, where the reader is. */
    date,
    ago(time: string): string {
      const past = since(time);
      return past ? relativeFormat.value.format(-past.count, past.unit) : date(time);
    },
    /** How long something took, in words that both languages share. */
    duration(from: string, until: string | Date): string {
      const minutes = Math.round((new Date(until).getTime() - new Date(from).getTime()) / 60_000);
      const [hours, rest] = [Math.floor(minutes / 60), minutes % 60];
      return minutes < 1 ? '< 1 min' : [hours && `${number(hours)} h`, rest && `${rest} min`].filter(Boolean).join(' ');
    },
    moment: (time: string) => momentFormat.value.format(new Date(time)),
    time: (time: string) => timeFormat.value.format(new Date(time)),
    /** The day of a moment as a heading for what happened on it. */
    dayTitle(time: string): string {
      const past = since(time);
      const recent = past && (past.unit !== 'day' ? 0 : past.count === 1 ? -1 : null);
      const words = recent === null ? longFormat.value.format(new Date(time)) : relativeFormat.value.format(recent, 'day');
      return words.charAt(0).toLocaleUpperCase(language.value) + words.slice(1);
    },
    size: (bytes: number) => (bytes < 1e9 ? sizes.value[0]!.format(bytes / 1e6) : sizes.value[1]!.format(bytes / 1e9)),
    async setLanguage(next: Language) {
      localStorage.setItem(STORED, next);
      document.documentElement.lang = next;
      await service.setLanguage(next);
    },
  };
}
