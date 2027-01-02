import type { Component } from 'vue';
import type { Permission } from './api/contracts';
import type { TextKey } from './i18n';
import { may } from './session';

interface AdminPage {
  /** The name of its route and its path below /admin. */
  name: string;
  text: TextKey;
  icon: string;
  needs: Permission;
  view: () => Promise<Component>;
}

/** The pages for whoever looks after the service, as their navigation shows them. The first one that somebody may see opens. */
export const adminPages: { text: TextKey; pages: AdminPage[] }[] = [
  {
    text: 'admin.group.operation',
    pages: [
      { name: 'state', text: 'admin.page.state', icon: 'heart-pulse', needs: 'admin', view: () => import('./views/StateView.vue') },
      { name: 'activity', text: 'admin.page.activity', icon: 'history', needs: 'admin', view: () => import('./views/ActivityView.vue') },
    ],
  },
  {
    text: 'admin.group.access',
    pages: [{ name: 'callers', text: 'admin.page.callers', icon: 'users', needs: 'admin', view: () => import('./views/CallersView.vue') }],
  },
  {
    text: 'admin.group.data',
    pages: [
      { name: 'regions', text: 'admin.page.regions', icon: 'map', needs: 'publish', view: () => import('./views/RegionsView.vue') },
      { name: 'runs', text: 'admin.page.runs', icon: 'calendar-clock', needs: 'publish', view: () => import('./views/RunsView.vue') },
      { name: 'imports', text: 'admin.page.imports', icon: 'database', needs: 'publish', view: () => import('./views/ImportsView.vue') },
      { name: 'quality', text: 'admin.page.quality', icon: 'shield', needs: 'edit', view: () => import('./views/QualityView.vue') },
    ],
  },
];

export const allowedAdminPages = () =>
  adminPages.map((group) => ({ ...group, pages: group.pages.filter((page) => may(page.needs)) })).filter((group) => group.pages.length);
