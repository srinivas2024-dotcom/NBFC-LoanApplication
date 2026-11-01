import { Routes } from '@angular/router';
import { roleGuard } from '@nbfc/shared';

/**
 * Exposed to the shell as `mfe-admin/./routes`, mounted under /admin. The shell lets Admin and
 * Credit Manager in (both may see the dashboard); everything else here is Admin-only.
 */
export const REMOTE_ROUTES: Routes = [
  {
    path: '',
    title: 'Dashboard · NBFC',
    loadComponent: () => import('./pages/dashboard-page').then((m) => m.DashboardPage),
  },
  {
    path: '',
    canMatch: [roleGuard('Admin')],
    children: [
      { path: 'users', title: 'Users · NBFC', loadComponent: () => import('./pages/users-page').then((m) => m.UsersPage) },
      { path: 'products', title: 'Products · NBFC', loadComponent: () => import('./pages/products-page').then((m) => m.ProductsPage) },
      {
        path: 'authority-limits',
        title: 'Authority limits · NBFC',
        loadComponent: () => import('./pages/authority-limits-page').then((m) => m.AuthorityLimitsPage),
      },
    ],
  },
];
