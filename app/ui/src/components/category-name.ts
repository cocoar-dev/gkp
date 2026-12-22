import { useText } from '../i18n';
import { categoryOf } from '../session';

/** The name of a category in the language of the user. */
export function useCategoryName(): (key: string) => string {
  const { language } = useText();
  return (key) => categoryOf(key).category?.[language.value] ?? key;
}
