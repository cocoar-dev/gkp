import { createRouter, createWebHistory } from 'vue-router';
import type { Permission } from './api/contracts';

declare module 'vue-router' {
  interface RouteMeta {
    needs?: Permission;
  }
}

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', name: 'home', component: () => import('./views/HomeView.vue') },
    { path: '/search', name: 'discover', component: () => import('./views/DiscoverView.vue') },
    { path: '/places/:id', name: 'place', component: () => import('./views/PlaceView.vue'), props: true },
    { path: '/connect', name: 'connect', component: () => import('./views/ConnectView.vue') },
    { path: '/new', name: 'create', component: () => import('./views/EditView.vue'), meta: { needs: 'edit' } },
    { path: '/places/:id/edit', name: 'edit', component: () => import('./views/EditView.vue'), props: true, meta: { needs: 'edit' } },
    { path: '/reports', name: 'reports', component: () => import('./views/ReportsView.vue'), meta: { needs: 'suggest' } },
    { path: '/reviews/:id(\\d+)?', name: 'reviews', component: () => import('./views/ReviewsView.vue'), props: true, meta: { needs: 'edit' } },
    { path: '/imports', name: 'imports', component: () => import('./views/ImportsView.vue'), meta: { needs: 'publish' } },
    { path: '/quality', name: 'quality', component: () => import('./views/QualityView.vue'), meta: { needs: 'edit' } },
    { path: '/:path(.*)*', name: 'not-found', component: () => import('./views/NotFoundView.vue') },
  ],
});
