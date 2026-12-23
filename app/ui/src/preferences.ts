import { ref, watch } from 'vue';

export type Theme = 'light' | 'dark' | 'system';

const STORED = 'gkp.theme';
const stored = localStorage.getItem(STORED);

export const theme = ref<Theme>(stored === 'light' || stored === 'dark' ? stored : 'system');

/** Whether the page is dark now. */
export const dark = ref(false);

const systemDark = matchMedia('(prefers-color-scheme: dark)');
const touch = matchMedia('(pointer: coarse), (max-width: 700px)');

function apply(): void {
  const { classList } = document.documentElement;
  const now = theme.value === 'dark' || (theme.value === 'system' && systemDark.matches);
  classList.toggle('dark-mode', now);
  dark.value = now;
  // Larger targets for fingers.
  classList.toggle('coar-mobile', touch.matches);
}

export function applyPreferences(): void {
  apply();
  systemDark.addEventListener('change', apply);
  touch.addEventListener('change', apply);
  watch(theme, (value) => {
    localStorage.setItem(STORED, value);
    apply();
  });
}
