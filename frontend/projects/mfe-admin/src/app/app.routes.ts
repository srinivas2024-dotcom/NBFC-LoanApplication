import { Routes } from '@angular/router';
import { ForbiddenPage, LoginPage, roleGuard, SHELL_URL } from '@nbfc/shared';
import { REMOTE_ROUTES } from './remote.routes';

/** Standalone (ng serve mfe-admin) routes: same URLs as inside the shell. */
export const routes: Routes = [
  { path: 'login', component: LoginPage, data: { allowRegister: false } },
  { path: 'forbidden', component: ForbiddenPage, data: { portalUrl: SHELL_URL } },
  { path: 'admin', canMatch: [roleGuard('Admin', 'CreditManager')], children: REMOTE_ROUTES },
  { path: '**', redirectTo: 'admin' },
];
