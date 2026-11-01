import { Routes } from '@angular/router';
import { authGuard, ForbiddenPage, guestGuard, LoginPage, roleGuard, roleHomeRedirect } from '@nbfc/shared';
import { ShellLayout } from './layout/shell-layout';
import { NotFoundPage } from './pages/status-pages';
import { RegisterPage } from './pages/register-page';
import { loadRemoteRoutes } from './remote';

/**
 * Role → area mapping (mirrors the gateway/service policies):
 *   Customer                    → /applications  (mfe-applications)
 *   LoanOfficer, CreditManager  → /review        (mfe-underwriting)
 *   Admin, CreditManager        → /admin         (mfe-admin; finer per-page guards inside the remote)
 */
export const routes: Routes = [
  { path: 'login', canMatch: [guestGuard], component: LoginPage, title: 'Sign in · NBFC' },
  { path: 'register', canMatch: [guestGuard], component: RegisterPage, title: 'Create account · NBFC' },
  {
    path: '',
    component: ShellLayout,
    canMatch: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: roleHomeRedirect },
      {
        path: 'applications',
        canMatch: [roleGuard('Customer')],
        loadChildren: loadRemoteRoutes('mfeApplications'),
      },
      {
        path: 'review',
        canMatch: [roleGuard('LoanOfficer', 'CreditManager')],
        loadChildren: loadRemoteRoutes('mfeUnderwriting'),
      },
      {
        path: 'admin',
        canMatch: [roleGuard('Admin', 'CreditManager')],
        loadChildren: loadRemoteRoutes('mfeAdmin'),
      },
      { path: 'forbidden', component: ForbiddenPage, title: 'Access denied · NBFC' },
      { path: '**', component: NotFoundPage, title: 'Not found · NBFC' },
    ],
  },
  // Anonymous user on an unknown URL: authGuard on the layout already redirected to /login.
  { path: '**', redirectTo: 'login' },
];
