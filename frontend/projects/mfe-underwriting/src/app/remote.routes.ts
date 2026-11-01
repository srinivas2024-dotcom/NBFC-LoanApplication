import { Routes } from '@angular/router';

/** Exposed to the shell as `mfe-underwriting/./routes`, mounted under /review (LoanOfficer, CreditManager). */
export const REMOTE_ROUTES: Routes = [
  {
    path: '',
    title: 'Review queue · NBFC',
    loadComponent: () => import('./pages/review-queue').then((m) => m.ReviewQueuePage),
  },
  {
    path: 'tasks/:id',
    title: 'Review task · NBFC',
    loadComponent: () => import('./pages/task-detail').then((m) => m.TaskDetailPage),
  },
  {
    path: 'applications',
    title: 'All applications · NBFC',
    loadComponent: () => import('./pages/applications-list').then((m) => m.ApplicationsListPage),
  },
  {
    path: 'applications/:id',
    title: 'Application · NBFC',
    loadComponent: () => import('./pages/staff-application-detail').then((m) => m.StaffApplicationDetailPage),
  },
  {
    path: 'kyc',
    title: 'KYC reviews · NBFC',
    loadComponent: () => import('./pages/kyc-queue').then((m) => m.KycQueuePage),
  },
  {
    path: 'kyc/:id',
    title: 'KYC case · NBFC',
    loadComponent: () => import('./pages/kyc-case-detail').then((m) => m.KycCaseDetailPage),
  },
  {
    path: 'loan-accounts',
    title: 'Loan accounts · NBFC',
    loadComponent: () => import('./pages/loan-accounts').then((m) => m.LoanAccountsPage),
  },
];
