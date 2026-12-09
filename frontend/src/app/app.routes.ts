import { Routes } from '@angular/router';
import { authGuard, guestGuard, landingGuard, roleGuard } from './core/auth/auth.guards';

const placeholder = () =>
  import('./landing/landing-placeholder-page').then((m) => m.LandingPlaceholderPage);

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [landingGuard], children: [] },
  { path: 'status', loadComponent: () => import('./status/status-page').then((m) => m.StatusPage) },
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./login/login-page').then((m) => m.LoginPage),
  },
  {
    path: 'my-requests',
    canActivate: [authGuard, roleGuard('Requester')],
    loadComponent: placeholder,
    data: { title: 'My Requests', note: 'The request list arrives in the next step.' },
  },
  {
    path: 'assigned',
    canActivate: [authGuard, roleGuard('Assignee')],
    loadComponent: placeholder,
    data: { title: 'Assigned Requests', note: 'This screen arrives in Sprint 2.' },
  },
  {
    path: 'dashboard',
    canActivate: [authGuard, roleGuard('Admin')],
    loadComponent: placeholder,
    data: { title: 'Dashboard', note: 'This screen arrives in Sprint 4.' },
  },
  { path: '**', redirectTo: '' },
];