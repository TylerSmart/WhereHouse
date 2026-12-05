import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
    canActivate: [guestGuard],
  },
  {
    path: '',
    loadComponent: () =>
      import('./features/shell/app-shell/app-shell.component').then((m) => m.AppShellComponent),
    canActivate: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard',
      },
      {
        path: 'dashboard',
        loadComponent: () =>
          import('./features/dashboard/dashboard.component').then((m) => m.DashboardComponent),
        data: { fullWidth: true },
      },
      {
        path: 'scan/:code',
        loadComponent: () =>
          import('./features/dashboard/dashboard.component').then((m) => m.DashboardComponent),
        data: { fullWidth: true },
      },
      {
        path: 'loadouts',
        loadComponent: () =>
          import('./features/loadouts/loadouts-workspace/loadouts-workspace.component').then(
            (m) => m.LoadoutsWorkspaceComponent,
          ),
      },
      {
        path: 'action-center',
        loadComponent: () =>
          import('./features/action-center/action-center-workspace/action-center-workspace.component').then(
            (m) => m.ActionCenterWorkspaceComponent,
          ),
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'dashboard',
  },
];
