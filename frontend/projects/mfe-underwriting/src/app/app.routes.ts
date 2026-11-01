import { Routes } from '@angular/router';
import { ForbiddenPage, LoginPage, roleGuard } from '@nbfc/shared';
import { REMOTE_ROUTES } from './remote.routes';

/** Standalone (ng serve mfe-underwriting) routes: same URLs as inside the shell. */
export const routes: Routes = [
  { path: 'login', component: LoginPage, data: { allowRegister: false } },
  { path: 'forbidden', component: ForbiddenPage },
  { path: 'review', canMatch: [roleGuard('LoanOfficer', 'CreditManager')], children: REMOTE_ROUTES },
  { path: '**', redirectTo: 'review' },
];
