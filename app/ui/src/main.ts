import { CoarOverlayPlugin } from '@cocoar/vue-ui';
import '@cocoar/vue-ui/fonts/compact';
import '@cocoar/vue-ui/styles';
import { createApp } from 'vue';
import App from './App.vue';
import { createLocalization } from './i18n';
import { applyPreferences } from './preferences';
import { router } from './router';
import { loadSession } from './session';
// The Theme Editor of the library writes this file from theme.json. Never edit it, `pnpm theme` does.
import './coar-theme--gkp.css';
import './style.css';

applyPreferences();
void loadSession();
createApp(App).use(createLocalization()).use(CoarOverlayPlugin).use(router).mount('#app');
if (import.meta.env.MODE === 'theme') void import('./theme-editor').then(({ openThemeEditor }) => openThemeEditor());
