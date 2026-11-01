import { ApplicationDetailDto, ApplicationStatus } from '@nbfc/shared';

export interface TrackerStep {
  label: string;
  state: 'done' | 'current' | 'failed' | 'todo';
}

const STEPS: { label: string; statuses: ApplicationStatus[] }[] = [
  { label: 'Draft', statuses: ['Draft'] },
  { label: 'Submitted', statuses: ['Submitted'] },
  { label: 'KYC', statuses: ['KycPending', 'KycManualReview'] },
  { label: 'Credit check', statuses: ['CreditCheckPending'] },
  { label: 'Under review', statuses: ['UnderReview'] },
  { label: 'Sanctioned', statuses: ['Sanctioned'] },
  { label: 'Disbursement', statuses: ['DisbursementPending'] },
  { label: 'Disbursed', statuses: ['Disbursed'] },
];

/** Statuses where the back office (saga) is working and the page should poll for changes. */
export const IN_PROGRESS: ReadonlySet<ApplicationStatus> = new Set([
  'Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview', 'DisbursementPending',
]);

export const WITHDRAWABLE: ReadonlySet<ApplicationStatus> = new Set([
  'Draft', 'Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview',
]);

/**
 * Builds the progress tracker. For Rejected/Cancelled, the step where it stopped is marked failed,
 * taken from the status the application was in when it moved to the terminal state.
 */
export function trackerSteps(app: ApplicationDetailDto): TrackerStep[] {
  const status = app.summary.status;
  const terminalFailure = status === 'Rejected' || status === 'Cancelled';
  const stoppedAt = terminalFailure
    ? ([...app.history].reverse().find((h) => h.toStatus === status)?.fromStatus ?? 'Draft')
    : status;
  const index = Math.max(0, STEPS.findIndex((s) => s.statuses.includes(stoppedAt)));

  return STEPS.map((s, i) => ({
    label: s.label,
    state:
      status === 'Disbursed' || i < index ? 'done'
      : i === index ? (terminalFailure ? 'failed' : 'current')
      : 'todo',
  }));
}

/** What the customer should know about the current status, in plain language. */
export function statusMessage(status: ApplicationStatus): string {
  switch (status) {
    case 'Draft': return 'Your application is saved as a draft. Submit it when you are ready.';
    case 'Submitted': return 'We have received your application and are starting the checks.';
    case 'KycPending': return 'We are verifying your identity (PAN, Aadhaar, CKYC).';
    case 'KycManualReview': return 'An officer is reviewing your KYC documents. This usually takes less than a working day.';
    case 'CreditCheckPending': return 'We are checking your credit bureau report and eligibility.';
    case 'UnderReview': return 'Our credit team is reviewing your application.';
    case 'Sanctioned': return 'Your loan is sanctioned. Review the Key Fact Statement below and accept the offer to proceed.';
    case 'DisbursementPending': return 'You accepted the offer. We are transferring the money to your bank account.';
    case 'Disbursed': return 'The loan amount has been credited to your bank account.';
    case 'Rejected': return 'We are unable to approve this application.';
    case 'Cancelled': return 'This application was cancelled.';
  }
}

export const INDIAN_STATES: { code: string; name: string }[] = [
  ['AN', 'Andaman and Nicobar Islands'], ['AP', 'Andhra Pradesh'], ['AR', 'Arunachal Pradesh'], ['AS', 'Assam'], ['BR', 'Bihar'],
  ['CH', 'Chandigarh'], ['CG', 'Chhattisgarh'], ['DH', 'Dadra and Nagar Haveli and Daman and Diu'], ['DL', 'Delhi'], ['GA', 'Goa'],
  ['GJ', 'Gujarat'], ['HR', 'Haryana'], ['HP', 'Himachal Pradesh'], ['JK', 'Jammu and Kashmir'], ['JH', 'Jharkhand'],
  ['KA', 'Karnataka'], ['KL', 'Kerala'], ['LA', 'Ladakh'], ['LD', 'Lakshadweep'], ['MP', 'Madhya Pradesh'], ['MH', 'Maharashtra'],
  ['MN', 'Manipur'], ['ML', 'Meghalaya'], ['MZ', 'Mizoram'], ['NL', 'Nagaland'], ['OD', 'Odisha'], ['PY', 'Puducherry'],
  ['PB', 'Punjab'], ['RJ', 'Rajasthan'], ['SK', 'Sikkim'], ['TN', 'Tamil Nadu'], ['TS', 'Telangana'], ['TR', 'Tripura'],
  ['UP', 'Uttar Pradesh'], ['UK', 'Uttarakhand'], ['WB', 'West Bengal'],
].map(([code, name]) => ({ code, name }));
