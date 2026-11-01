import { DatePipe, DecimalPipe, UpperCasePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { catchError, of } from 'rxjs';
import {
  ApplicationStatus,
  CreditApi,
  CustomerCreditCheckDto,
  CustomersApi,
  HumanizePipe,
  InrPipe,
  KycCaseDto,
  StatusBadge,
} from '@nbfc/shared';

/** Where each workflow status sits, to know which checks have started / finished. */
const ORDER: ApplicationStatus[] = [
  'Draft', 'Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview', 'Sanctioned', 'DisbursementPending', 'Disbursed',
];

const KYC_LABELS: Record<string, string> = {
  Pan: 'PAN (Income Tax Department)',
  Aadhaar: 'Aadhaar offline e-KYC',
  Ckyc: 'CKYC registry',
  NameMatch: 'Name match with PAN',
  AgeCheck: 'Age within policy',
};

/**
 * Live view of the automated checks the loan saga runs after submission: KYC (Customers service) and the
 * credit bureau check (Credit service). Reloads whenever the application status changes.
 */
@Component({
  selector: 'mfe-verification-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, DecimalPipe, UpperCasePipe, InrPipe, HumanizePipe, StatusBadge],
  template: `
    <div class="grid grid-2" style="margin-bottom: 1rem">
      <!-- KYC -->
      <section class="card">
        <div class="card-title">
          <h3>1. Identity verification (KYC)</h3>
          <nbfc-status [value]="kycBadge()" />
        </div>
        @switch (kycPhase()) {
          @case ('waiting') {
            <p class="muted" style="margin: 0">Starts automatically when you submit the application.</p>
          }
          @case ('running') {
            <div class="spinner-row" style="padding: .75rem 0; justify-content: flex-start"><span class="spinner"></span>Verifying PAN, Aadhaar and CKYC…</div>
          }
          @default {
            @if (kyc(); as k) {
              <ul class="checklist">
                @for (c of k.checks; track c.checkType) {
                  <li>
                    <span [class]="c.status === 'Passed' ? 'ok' : 'todo'">{{ c.status === 'Passed' ? '✓' : c.status === 'Failed' ? '✕' : '!' }}</span>
                    <span style="flex: 1">{{ label(c.checkType) }}<div class="muted" style="font-size: .8rem">{{ c.detail }}</div></span>
                    <nbfc-status [value]="c.status" />
                  </li>
                }
              </ul>
              @if (k.status === 'ManualReview') {
                <div class="alert alert-warn" style="margin: .75rem 0 0">
                  Some checks need a closer look, so a loan officer is reviewing your documents. You don't need to do anything.
                </div>
              }
              @if (k.decisionReason && k.status !== 'Verified') {
                <p class="muted" style="margin: .5rem 0 0">Reason: {{ k.decisionReason }}</p>
              }
              @if (k.completedAt) {
                <p class="muted" style="font-size: .8rem; margin: .5rem 0 0">
                  {{ k.reviewedBy ? 'Reviewed by a loan officer' : 'Verified automatically' }} on {{ k.completedAt | date: 'dd MMM yyyy, h:mm a' }}
                </p>
              }
            } @else {
              <p class="muted" style="margin: 0">{{ terminal() ? 'No KYC result is available.' : 'Your KYC is verified.' }}</p>
            }
          }
        }
      </section>

      <!-- Credit bureau -->
      <section class="card">
        <div class="card-title">
          <h3>2. Credit bureau check</h3>
          <nbfc-status [value]="creditBadge()" />
        </div>
        @switch (creditPhase()) {
          @case ('waiting') {
            <p class="muted" style="margin: 0">Runs right after your KYC is verified.</p>
          }
          @case ('running') {
            <div class="spinner-row" style="padding: .75rem 0; justify-content: flex-start"><span class="spinner"></span>Fetching your credit report and checking eligibility…</div>
          }
          @case ('skipped') {
            <p class="muted" style="margin: 0">Not run, because the application stopped before this step.</p>
          }
          @default {
            @if (credit(); as c) {
              <div class="grid grid-3">
                <div class="stat">
                  <span class="stat-label">{{ c.bureau | uppercase }} score</span>
                  <span class="stat-value">{{ c.bureauScore ?? 'No history' }}</span>
                  <span class="stat-sub">pulled {{ c.bureauPulledAt | date: 'dd MMM yyyy' }}</span>
                </div>
                <div class="stat"><span class="stat-label">Risk grade</span><span class="stat-value">{{ c.riskGrade }}</span></div>
                <div class="stat"><span class="stat-label">Eligible up to</span><span class="stat-value">{{ c.eligibleAmount | inr: 'compact' }}</span></div>
              </div>
              <dl class="kv" style="margin-top: .75rem">
                <dt>Active loans / cards</dt><dd>{{ c.activeAccounts }}</dd>
                <dt>Credit enquiries (6 months)</dt><dd>{{ c.enquiries6M }}</dd>
                @if (c.foirPct !== null) { <dt>EMIs as % of income</dt><dd>{{ c.foirPct | number: '1.0-1' }}% (incl. this loan)</dd> }
                @if (c.ltvPct !== null) { <dt>Loan to gold value</dt><dd>{{ c.ltvPct | number: '1.0-1' }}%</dd> }
              </dl>
              <h4 style="margin: 1rem 0 .25rem">Eligibility checks</h4>
              <ul class="checklist">
                @for (r of c.rules; track r.rule) {
                  <li>
                    <span [class]="r.result === 'Pass' ? 'ok' : 'todo'">{{ r.result === 'Pass' ? '✓' : r.result === 'Fail' ? '✕' : '!' }}</span>
                    <span style="flex: 1">{{ r.rule | humanize }}<div class="muted" style="font-size: .8rem">{{ r.detail }}</div></span>
                  </li>
                }
              </ul>
            } @else {
              <p class="muted" style="margin: 0">Credit check completed.</p>
            }
          }
        }
      </section>
    </div>
  `,
  styles: `:host { display: block; }`,
})
export class VerificationPanel {
  private readonly customers = inject(CustomersApi);
  private readonly creditApi = inject(CreditApi);

  readonly applicationId = input.required<string>();
  readonly status = input.required<ApplicationStatus>();
  /** For Rejected / Cancelled: the status the application was in when it stopped. */
  readonly stoppedAt = input<ApplicationStatus | null>(null);

  protected readonly kyc = signal<KycCaseDto | null>(null);
  protected readonly credit = signal<CustomerCreditCheckDto | null>(null);

  /** The furthest point the workflow reached (for terminal statuses, where it stopped). */
  private readonly reached = computed(() => {
    const s = this.status();
    const at = s === 'Rejected' || s === 'Cancelled' ? (this.stoppedAt() ?? 'Draft') : s;
    return Math.max(0, ORDER.indexOf(at));
  });
  protected readonly terminal = computed(() => this.status() === 'Rejected' || this.status() === 'Cancelled');

  protected readonly kycPhase = computed(() => {
    const r = this.reached();
    if (r <= ORDER.indexOf('Submitted') && !this.kyc()) return this.terminal() || r === 0 ? 'waiting' : 'running';
    if (this.status() === 'KycPending' && !this.kyc()) return 'running';
    return 'done';
  });

  protected readonly creditPhase = computed(() => {
    const r = this.reached();
    const creditAt = ORDER.indexOf('CreditCheckPending');
    if (r < creditAt) return this.terminal() ? 'skipped' : 'waiting';
    if (this.status() === 'CreditCheckPending' || (!this.credit() && !this.terminal() && r === creditAt)) return 'running';
    return 'done';
  });

  protected readonly kycBadge = computed(() => {
    const k = this.kyc();
    if (k) return k.status;
    return this.kycPhase() === 'running' ? 'Pending' : this.kycPhase() === 'waiting' ? 'NotStarted' : 'Verified';
  });

  protected readonly creditBadge = computed(() => {
    const c = this.credit();
    if (c) return c.outcome;
    return { waiting: 'NotStarted', running: 'Pending', skipped: 'NotStarted', done: 'Completed' }[this.creditPhase()];
  });

  constructor() {
    effect(() => {
      const id = this.applicationId();
      this.status();
      untracked(() => this.load(id));
    });
  }

  protected label(checkType: string): string {
    return KYC_LABELS[checkType] ?? checkType;
  }

  private load(id: string): void {
    const r = this.reached();
    if (r >= ORDER.indexOf('Submitted') || this.terminal()) {
      this.customers.latestKyc(id).pipe(catchError(() => of(null))).subscribe((k) => this.kyc.set(k));
    }
    if (r >= ORDER.indexOf('CreditCheckPending')) {
      this.creditApi.myCreditCheck(id).pipe(catchError(() => of(null))).subscribe((c) => this.credit.set(c));
    }
  }
}
