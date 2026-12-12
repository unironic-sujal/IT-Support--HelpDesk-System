import { Routes } from '@angular/router';
import { authGuard, guestGuard, landingGuard, roleGuard } from './core/auth/auth.guards';
import { AppShell } from './layout/app-shell';

const placeholder = () =>
  import('./landing/landing-placeholder-page').then((m) => m.LandingPlaceholderPage);

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [landingGuard], children: [] },
  {
    path: 'status',
    title: 'API status',
    loadComponent: () => import('./status/status-page').then((m) => m.StatusPage),
  },
  {
    path: 'login',
    title: 'Sign in',
    canActivate: [guestGuard],
    loadComponent: () => import('./login/login-page').then((m) => m.LoginPage),
  },
  {
    path: '',
    component: AppShell,
    canActivate: [authGuard],
    children: [
      {
        path: 'my-requests',
        title: 'My Requests',
        canActivate: [roleGuard('Requester')],
        loadComponent: () => import('./requests/my-requests-page').then((m) => m.MyRequestsPage),
      },
      {
        path: 'requests/new',
        title: 'Raise a Request',
        canActivate: [roleGuard('Requester')],
        loadComponent: () => import('./requests/new-request-page').then((m) => m.NewRequestPage),
      },
      {
        path: 'requests/:id',
        title: 'Request details',
        loadComponent: () => import('./requests/request-detail-page').then((m) => m.RequestDetailPage),
      },
      {
        path: 'approvals',
        title: 'Pending Approvals',
        canActivate: [roleGuard('Requester', 'Admin')],
        loadComponent: () => import('./approvals/pending-approvals-page').then((m) => m.PendingApprovalsPage),
      },
      {
        path: 'assigned',
        title: 'Assigned Requests',
        canActivate: [roleGuard('Assignee')],
        loadComponent: () => import('./requests/assigned-requests-page').then((m) => m.AssignedRequestsPage),
      },
      {
        path: 'admin/requests',
        title: 'All Requests',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/all-requests-page').then((m) => m.AllRequestsPage),
      },
      {
        path: 'admin/routing',
        title: 'Assignee Routing',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/routing-page').then((m) => m.RoutingPage),
      },
      {
        path: 'dashboard',
        title: 'Dashboard',
        canActivate: [roleGuard('Admin')],
        loadComponent: placeholder,
        data: { title: 'Dashboard', note: 'This screen arrives in Sprint 4.' },
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
