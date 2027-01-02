import { Routes } from '@angular/router';
import { authGuard, guestGuard, landingGuard, passwordChangeGuard, roleGuard } from './core/auth/auth.guards';
import { AppShell } from './layout/app-shell';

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
    path: 'forgot-password',
    title: 'Forgot your password',
    canActivate: [guestGuard],
    loadComponent: () => import('./account/forgot-password-page').then((m) => m.ForgotPasswordPage),
  },
  {
    path: 'reset-password',
    title: 'Choose a new password',
    canActivate: [guestGuard],
    loadComponent: () => import('./account/reset-password-page').then((m) => m.ResetPasswordPage),
  },
  {
    path: 'set-password',
    title: 'Set a new password',
    canActivate: [passwordChangeGuard],
    loadComponent: () => import('./account/set-password-page').then((m) => m.SetPasswordPage),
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
        path: 'admin/users',
        title: 'System Management',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/users/users-page').then((m) => m.UsersPage),
      },
      {
        path: 'admin/sub-categories',
        title: 'Sub-categories',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/sub-categories/sub-categories-page').then((m) => m.SubCategoriesPage),
      },
      {
        path: 'admin/audit',
        title: 'Audit log',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/audit/audit-page').then((m) => m.AuditPage),
      },
      {
        path: 'admin/sign-ins',
        title: 'Sign-in history',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/sign-ins/sign-ins-page').then((m) => m.SignInsPage),
      },
      {
        path: 'admin/routing',
        title: 'Assignee Routing',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/routing-page').then((m) => m.RoutingPage),
      },
      {
        path: 'dashboard/trends',
        title: 'Trends',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/trends-page').then((m) => m.TrendsPage),
      },
      {
        path: 'dashboard',
        title: 'Dashboard',
        canActivate: [roleGuard('Admin')],
        loadComponent: () => import('./admin/dashboard-page').then((m) => m.DashboardPage),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
