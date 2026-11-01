import { Routes } from '@angular/router';

/** Exposed to the shell as `mfe-applications/./routes`, mounted under /applications (Customer only). */
export const REMOTE_ROUTES: Routes = [
  {
    path: '',
    title: 'My applications · NBFC',
    loadComponent: () => import('./pages/my-applications').then((m) => m.MyApplicationsPage),
  },
  {
    path: 'new',
    title: 'Apply for a loan · NBFC',
    loadComponent: () => import('./pages/apply-page').then((m) => m.ApplyPage),
  },
  {
    path: 'profile',
    title: 'Profile & KYC · NBFC',
    loadComponent: () => import('./pages/profile-page').then((m) => m.ProfilePage),
  },
  {
    path: 'loans',
    title: 'My loans · NBFC',
    loadComponent: () => import('./pages/my-loans').then((m) => m.MyLoansPage),
  },
  {
    path: ':id',
    title: 'Application status · NBFC',
    loadComponent: () => import('./pages/application-detail').then((m) => m.ApplicationDetailPage),
  },
];
