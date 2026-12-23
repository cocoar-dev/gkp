import { shallowRef } from 'vue';

/** Where the user left a list for one of its entries. */
export interface Left {
  /** What the list showed, such as its search. Another list has another place to come back to. */
  list: string;
  id: string;
  name: string;
  scrolled: number;
}

/** The scroll area around an element: the panel of a `SplitLayout` or a whole page. */
const areaOf = (element: HTMLElement) => element.closest<HTMLElement>('.side, .page')!;

/** Remembers the place in the lists of a page. It outlives the page, as going back may take a way through others. */
export function wayBack() {
  const left = shallowRef<Left | null>(null);
  return {
    left,
    leave(from: HTMLElement, entry: Omit<Left, 'scrolled'>): void {
      left.value = { ...entry, scrolled: areaOf(from).scrollTop };
    },
    /** Puts the list back to where it was. */
    scrollBack(list: HTMLElement): void {
      areaOf(list).scrollTop = left.value?.scrolled ?? 0;
    },
    /** Goes on at the entry the user opened. Returns whether the list still has it. */
    focusEntry(list: HTMLElement): boolean {
      const entry = list.querySelector<HTMLElement>(`[data-entry="${CSS.escape(left.value?.id ?? '')}"]`);
      if (!entry) return false;
      const [box, area] = [entry.getBoundingClientRect(), areaOf(list).getBoundingClientRect()];
      // The map opens entries that the list does not show at the moment.
      if (box.top < area.top || box.bottom > area.bottom) entry.scrollIntoView({ block: 'center' });
      entry.focus({ preventScroll: true });
      return true;
    },
  };
}

/** Shows a page that replaced another one from its top. The focus the old one took along goes to its heading. */
export function arrive(heading: HTMLElement | null | undefined): void {
  if (!heading) return;
  areaOf(heading).scrollTop = 0;
  if (document.activeElement === document.body) heading.focus({ preventScroll: true });
}
