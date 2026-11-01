import { Routes } from '@angular/router';
import { ForbiddenPage, LoginPage, roleGuard, SHELL_URL } from '@nbfc/shared';
import { REMOTE_ROUTES } from './remote.routes';

/** Standalone (ng serve mfe-applications) routes: same URLs as inside the shell, so absolute links keep working. */
export const routes: Routes = [
  { path: 'login', component: LoginPage, data: { allowRegister: false } },
  { path: 'forbidden', component: ForbiddenPage, data: { portalUrl: SHELL_URL } },
  { path: 'applications', canMatch: [roleGuard('Customer')], children: REMOTE_ROUTES },
  { path: '**', redirectTo: 'applications' },
];
