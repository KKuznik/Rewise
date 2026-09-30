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
    path: '',
    pathMatch: 'full',
    canActivate: [authGuard],
    loadComponent: () => import('./library/library').then((m) => m.Library),
  },
  { path: '**', redirectTo: '' },
];
