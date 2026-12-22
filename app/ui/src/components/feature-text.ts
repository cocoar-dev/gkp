import type { Feature } from '../api/contracts';
import { inLanguage } from '../domain/attributes';
import { useText } from '../i18n';
import { session } from '../session';

/** A feature as the user reads it, such as `Themed bar: Prison`. */
export function useFeatureText(): (feature: Feature) => string {
  const { language } = useText();
  return ({ key, note }) => {
    const name = session.reference.features.find((f) => f.key === key)?.[language.value] ?? key;
    return [name, inLanguage(note, language.value)].filter(Boolean).join(': ');
  };
}
