import { ref, watch } from 'vue';

export type Theme = 'light' | 'dark' | 'system';

const STORED = 'gkp.theme';
const stored = localStorage.getItem(STORED);

export const theme = ref<Theme>(stored === 'light' || stored === 'dark' ? stored : 'system');

const systemDark = matchMedia('(prefers-color-scheme: dark)');
const touch = matchMedia('(pointer: coarse), (max-width: 700px)');

function apply(): void {
  const { classList } = document.documentElement;
  classList.toggle('dark-mode', theme.value === 'dark' || (theme.value === 'system' && systemDark.matches));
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
