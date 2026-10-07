import { Routes } from '@angular/router';

import { authGuard, guestGuard } from './auth/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./login/login').then((m) => m.Login),
  },
  {
    path: 'register',
    canActivate: [guestGuard],
    loadComponent: () => import('./register/register').then((m) => m.Register),
  },
  {
    path: 'articles/new',
    canActivate: [authGuard],
    loadComponent: () => import('./article-new/article-new').then((m) => m.ArticleNew),
  },
  {
    path: 'articles/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./article/article').then((m) => m.Article),
  },
  {
    path: 'tests/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./test/test').then((m) => m.Test),
  },
  {
    path: 'settings',
    canActivate: [authGuard],
    loadComponent: () => import('./settings/settings').then((m) => m.Settings),
  },
  {
    path: '',
    pathMatch: 'full',
    canActivate: [authGuard],
    loadComponent: () => import('./library/library').then((m) => m.Library),
  },
  // Development only: ngDevMode is replaced with false in production builds, so this route and its
  // lazy chunk are dropped from dist (isDevMode() is a call and would not be eliminated). No authGuard.
  ...(typeof ngDevMode === 'undefined' || ngDevMode
    ? [
        {
          path: 'dev/kitchen-sink',
          loadComponent: () => import('./dev/kitchen-sink').then((m) => m.KitchenSink),
        },
      ]
    : []),
  { path: '**', redirectTo: '' },
];
