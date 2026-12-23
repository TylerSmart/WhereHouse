import { Routes } from '@angular/router';
import { APP_NAME } from './app.branding';
import { authGuard, guestGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
    canActivate: [guestGuard],
  },
  {
    path: 'about',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'about' },
    title: `${APP_NAME} | About`,
  },
  {
    path: 'privacy',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'privacy' },
    title: `${APP_NAME} | Privacy Policy`,
  },
  {
    path: 'terms',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'terms' },
    title: `${APP_NAME} | Terms of Service`,
  },
  {
    path: 'oauth/authorize',
    loadComponent: () =>
      import('./features/oauth-consent/oauth-consent/oauth-consent.component').then(
        (m) => m.OAuthConsentComponent,
      ),
    canActivate: [authGuard],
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
          import('./features/dashboard/dashboard/dashboard.component').then(
            (m) => m.DashboardComponent,
          ),
        data: { fullWidth: true },
      },
      {
        path: 'scan/:code',
        loadComponent: () =>
          import('./features/dashboard/dashboard/dashboard.component').then(
            (m) => m.DashboardComponent,
          ),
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
      {
        path: 'labels',
        loadComponent: () =>
          import('./features/labels/label-studio/label-studio.component').then(
            (m) => m.LabelStudioComponent,
          ),
      },
      {
        path: 'declutter',
        loadComponent: () =>
          import('./features/declutter/declutter-workspace/declutter-workspace.component').then(
            (m) => m.DeclutterWorkspaceComponent,
          ),
      },
      {
        path: 'vault',
        loadComponent: () =>
          import('./features/vault/vault-workspace/vault-workspace.component').then(
            (m) => m.VaultWorkspaceComponent,
          ),
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'dashboard',
  },
];
