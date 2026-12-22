import { CoarOverlayPlugin } from '@cocoar/vue-ui';
import '@cocoar/vue-ui/fonts/compact';
import '@cocoar/vue-ui/styles';
import { createApp } from 'vue';
import App from './App.vue';
import { createLocalization } from './i18n';
import { applyPreferences } from './preferences';
import { router } from './router';
import { loadSession } from './session';
// The preset "Calm Workspace" as the Theme Editor of the library writes it. Export it again after an update
// of the library and never edit it: what the app sets itself is in style.css.
import './coar-theme--calm-workspace.css';
import './style.css';

applyPreferences();
void loadSession();
createApp(App).use(createLocalization()).use(CoarOverlayPlugin).use(router).mount('#app');
