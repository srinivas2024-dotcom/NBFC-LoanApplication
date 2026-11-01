import { Pipe, PipeTransform } from '@angular/core';

const inrWhole = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 });
const inrPaise = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', minimumFractionDigits: 2 });
const compact = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', notation: 'compact', maximumFractionDigits: 1 });

/** ₹ in Indian digit grouping: 12,50,000. `paise` keeps two decimals (EMIs, fees); `compact` gives ₹12.5L. */
@Pipe({ name: 'inr' })
export class InrPipe implements PipeTransform {
  transform(value: number | null | undefined, mode: 'whole' | 'paise' | 'compact' = 'whole'): string {
    if (value === null || value === undefined || Number.isNaN(value)) return '—';
    return (mode === 'paise' ? inrPaise : mode === 'compact' ? compact : inrWhole).format(value);
  }
}

const LABELS: Record<string, string> = {
  KycPending: 'KYC pending',
  KycManualReview: 'KYC manual review',
  CreditCheckPending: 'Credit check',
  UnderReview: 'Under review',
  DisbursementPending: 'Disbursement pending',
  OfficerReview: 'Officer review',
  CreditApproval: 'Credit approval',
  NotRecommend: 'Not recommended',
  SelfEmployed: 'Self-employed',
  CompanyProvided: 'Company provided',
  LoanOfficer: 'Loan Officer',
  CreditManager: 'Credit Manager',
  Emi: 'EMI',
  ManualReview: 'Manual review',
  Pan: 'PAN',
  Ckyc: 'CKYC',
  NameMatch: 'Name match',
  AgeCheck: 'Age check',
  Foir: 'FOIR (EMIs vs income)',
  Ltv: 'LTV (loan vs gold value)',
};

/** "KycManualReview" → "KYC manual review"; unknown PascalCase values are split into words. */
export function humanize(value: string | null | undefined): string {
  if (!value) return '—';
  return LABELS[value] ?? value.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^./, (c) => c.toUpperCase());
}

@Pipe({ name: 'humanize' })
export class HumanizePipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    return humanize(value);
  }
}
