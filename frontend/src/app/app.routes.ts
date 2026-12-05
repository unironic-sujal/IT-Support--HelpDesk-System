import { Routes } from '@angular/router';

export const routes: Routes = [
    { path: '', pathMatch: 'full', redirectTo: 'status' },
    { path: 'status', loadComponent: () => import('./status/status-page').then((m) => m.StatusPage) },
];
