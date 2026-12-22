import { createRouter, createWebHistory } from 'vue-router';
import type { Permission } from './api/contracts';
import DiscoverView from './views/DiscoverView.vue';

declare module 'vue-router' {
  interface RouteMeta {
    needs?: Permission;
  }
}

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/',
      component: DiscoverView,
      children: [
        { path: '', name: 'discover', component: () => import('./views/ResultsPanel.vue') },
        { path: 'places/:id', name: 'place', component: () => import('./views/PlacePanel.vue'), props: true },
      ],
    },
    { path: '/new', name: 'create', component: () => import('./views/EditView.vue'), meta: { needs: 'edit' } },
    { path: '/places/:id/edit', name: 'edit', component: () => import('./views/EditView.vue'), props: true, meta: { needs: 'edit' } },
    { path: '/reviews/:id(\\d+)?', name: 'reviews', component: () => import('./views/ReviewsView.vue'), props: true, meta: { needs: 'edit' } },
    { path: '/imports', name: 'imports', component: () => import('./views/ImportsView.vue'), meta: { needs: 'publish' } },
    { path: '/quality', name: 'quality', component: () => import('./views/QualityView.vue'), meta: { needs: 'edit' } },
    { path: '/:path(.*)*', name: 'not-found', component: () => import('./views/NotFoundView.vue') },
  ],
});
