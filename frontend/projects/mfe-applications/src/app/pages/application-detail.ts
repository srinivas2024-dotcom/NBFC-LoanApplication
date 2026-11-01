import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { catchError, EMPTY, filter, interval, Observable, switchMap } from 'rxjs';
import {
  ApiError,
  ApplicationDetailDto,
  ApplicationDocumentsDto,
  ApplicationDocumentsPanel,
  DocumentRequirementDto,
  ErrorAlert,
  HumanizePipe,
  InrPipe,
  LoanAccountPanel,
  LoansApi,
  Spinner,
  StatusBadge,
  ToastService,
} from '@nbfc/shared';
import { IN_PROGRESS, statusMessage, trackerSteps, WITHDRAWABLE } from '../application-status';
import { VerificationPanel } from '../components/verification-panel';
import { ReadinessService } from '../readiness';

/** Tick every 3 s; poll on every tick while automated steps run (seconds each), else every 5th tick (15 s). */
const TICK_MS = 3_000;
const SLOW_EVERY = 5;
const FAST: ReadonlySet<string> = new Set(['Submitted', 'KycPending', 'CreditCheckPending', 'DisbursementPending']);
/** Documents are shown while they can still change or be reviewed (until the credit decision). */
const DOCUMENT_STAGES: ReadonlySet<string> = new Set(['Draft', 'Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview']);

@Component({
  selector: 'mfe-application-detail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    RouterLink, FormsModule, DatePipe, DecimalPipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert, LoanAccountPanel, VerificationPanel,
    ApplicationDocumentsPanel,
  ],
  template: `
    <main class="page">
      <div class="breadcrumb"><a routerLink="..">My applications</a> / {{ app()?.summary?.applicationNumber ?? '…' }}</div>

      @if (!app() && !error()) {
        <nbfc-spinner />
      }
      <nbfc-error [error]="error()" />

      @if (app(); as a) {
        <header class="page-header">
          <div>
            <h1 class="row">
              <span class="mono">{{ a.summary.applicationNumber }}</span>
              <nbfc-status [value]="a.summary.status" />
            </h1>
            <p class="muted">
              {{ a.summary.productType | humanize }} loan · {{ a.summary.requestedAmount | inr }} for {{ a.summary.tenureMonths }} months
            </p>
          </div>
          <div class="row">
            @if (polling()) {
              <span class="muted" style="font-size: .8rem">Auto-refreshing</span>
            }
            <button type="button" class="btn btn-secondary btn-sm" (click)="reload()">Refresh</button>
          </div>
        </header>

        <!-- progress -->
        <section class="card" style="margin-bottom: 1rem">
          <ol class="tracker" aria-label="Application progress">
            @for (s of steps(); track s.label) {
              <li [class]="s.state" [attr.aria-current]="s.state === 'current' ? 'step' : null">{{ s.label }}</li>
            }
          </ol>
          <p style="margin: 1rem 0 0">{{ message() }}</p>
          @if (a.summary.statusReason) {
            <p class="muted" style="margin: .25rem 0 0">Reason: {{ a.summary.statusReason }}</p>
          }
        </section>

        <nbfc-error [error]="actionError()" />

        <!-- automated checks run by the loan saga after submission -->
        @if (a.summary.status !== 'Draft') {
          <mfe-verification-panel [applicationId]="a.summary.id" [status]="a.summary.status" [stoppedAt]="stoppedAt()" />
        }

        <!-- draft actions -->
        @if (a.summary.status === 'Draft') {
          <section class="card" style="margin-bottom: 1rem">
            <div class="row-between">
              <div>
                <h3>Ready to submit?</h3>
                @if (readiness.current(); as r) {
                  @if (!r.ready) {
                    <p class="muted" style="margin: 0">
                      Complete your <a routerLink="../profile">profile, KYC and bank account</a> first.
                    </p>
                  } @else if (!docs()?.allUploaded) {
                    <p class="muted" style="margin: 0">Upload the required documents below, then submit.</p>
                  } @else {
                    <p class="muted" style="margin: 0">Your profile and documents are complete. Submitting starts KYC and credit checks.</p>
                  }
                }
              </div>
              <button type="button" class="btn btn-primary" [disabled]="busy() || !readiness.current()?.ready || !docs()?.allUploaded" (click)="submitDraft()">
                Submit application
              </button>
            </div>
          </section>
        }

        <!-- documents: uploaded before submission, re-uploaded if an officer rejects one, until the credit decision -->
        @if (showDocuments()) {
          @if (docs(); as d) {
            @if (a.summary.status !== 'Draft' && d.canUpload && d.requirements.some(rejected)) {
              <div class="alert alert-warn">A loan officer rejected one of your documents. Upload a new copy below so your application can be approved.</div>
            }
          }
          <div style="margin-bottom: 1rem">
            <nbfc-application-documents [applicationId]="a.summary.id" [applicationStatus]="a.summary.status" (changed)="docs.set($event)" />
          </div>
        }

        <!-- sanction / key fact statement -->
        @if (a.sanction; as s) {
          <section class="card kfs" style="margin-bottom: 1rem">
            <div class="card-title">
              <h2>Key Fact Statement · <span class="mono">{{ s.sanctionNumber }}</span></h2>
              <nbfc-status [value]="s.status" />
            </div>
            <div class="grid grid-4">
              <div class="stat"><span class="stat-label">Sanctioned amount</span><span class="kfs-highlight">{{ s.sanctionedAmount | inr }}</span></div>
              <div class="stat"><span class="stat-label">{{ s.repaymentType === 'Emi' ? 'Monthly EMI' : 'Monthly interest' }}</span><span class="kfs-highlight">{{ s.installmentAmount | inr: 'paise' }}</span></div>
              <div class="stat"><span class="stat-label">Interest rate</span><span class="kfs-highlight">{{ s.interestRateAnnual | number: '1.2-2' }}%</span><span class="stat-sub">p.a., reducing balance</span></div>
              <div class="stat"><span class="stat-label">Annual Percentage Rate (APR)</span><span class="kfs-highlight">{{ s.apr | number: '1.2-2' }}%</span><span class="stat-sub">includes all fees</span></div>
            </div>
            <hr style="border: 0; border-top: 1px solid var(--border); margin: 1rem 0" />
            <dl class="kv">
              <dt>Tenure</dt><dd>{{ s.tenureMonths }} months ({{ s.repaymentType | humanize }})</dd>
              <dt>Processing fee</dt><dd>{{ s.processingFee | inr: 'paise' }} + GST {{ s.gstOnFee | inr: 'paise' }}</dd>
              <dt>Net amount credited to you</dt><dd>{{ s.netDisbursalAmount | inr: 'paise' }}</dd>
              <dt>Total interest</dt><dd>{{ s.totalInterest | inr: 'paise' }}</dd>
              <dt>Total amount repayable</dt><dd>{{ s.totalRepayable | inr: 'paise' }}</dd>
              @if (s.conditions) {
                <dt>Conditions</dt><dd>{{ s.conditions }}</dd>
              }
              <dt>Offer valid until</dt><dd>{{ s.expiresAt | date: 'dd MMM yyyy, h:mm a' }}</dd>
              @if (s.acceptedAt) {
                <dt>Accepted on</dt><dd>{{ s.acceptedAt | date: 'dd MMM yyyy, h:mm a' }}</dd>
              }
              @if (s.coolingOffEndsAt) {
                <dt>Cooling-off ends</dt><dd>{{ s.coolingOffEndsAt | date: 'dd MMM yyyy' }} (you may exit by repaying principal and proportionate APR, no penalty)</dd>
              }
              @if (s.declineOrRevokeReason) {
                <dt>Reason</dt><dd>{{ s.declineOrRevokeReason }}</dd>
              }
            </dl>

            @if (s.status === 'Issued' && a.summary.status === 'Sanctioned') {
              @if (!declining()) {
                <label class="check" style="margin-top: 1rem">
                  <input type="checkbox" [(ngModel)]="kfsRead" />
                  <span>I have read and understood the Key Fact Statement, including the APR and all charges.</span>
                </label>
                <div class="actions">
                  <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="declining.set(true)">Decline offer</button>
                  <button type="button" class="btn btn-success" [disabled]="busy() || !kfsRead" (click)="accept()">Accept offer</button>
                </div>
              } @else {
                <label class="field" style="margin-top: 1rem">
                  <span>Why are you declining? (helps us improve)</span>
                  <textarea [(ngModel)]="declineReason" maxlength="300"></textarea>
                </label>
                <div class="actions">
                  <button type="button" class="btn btn-secondary" (click)="declining.set(false)">Back</button>
                  <button type="button" class="btn btn-danger" [disabled]="busy() || declineReason.trim().length < 3" (click)="decline()">Confirm decline</button>
                </div>
              }
            }
          </section>
        }

        <!-- loan account, payout and EMI schedule (opened by the Disbursement service) -->
        @if (a.summary.status === 'DisbursementPending' || a.summary.status === 'Disbursed') {
          <div style="margin-bottom: 1rem">
            <nbfc-loan-account [applicationId]="a.summary.id" [applicationStatus]="a.summary.status" />
          </div>
        }

        <div class="split">
          <section class="card">
            <h3>Application details</h3>
            <dl class="kv">
              <dt>Product</dt><dd>{{ a.summary.productCode }} ({{ a.summary.productType | humanize }})</dd>
              <dt>Requested</dt><dd>{{ a.summary.requestedAmount | inr }}</dd>
              @if (a.eligibleAmount !== null) {
                <dt>Eligible amount</dt><dd>{{ a.eligibleAmount | inr }}</dd>
              }
              <dt>Tenure</dt><dd>{{ a.summary.tenureMonths }} months</dd>
              <dt>Repayment</dt><dd>{{ a.summary.repaymentType | humanize }}</dd>
              <dt>Purpose</dt><dd>{{ a.purpose }}</dd>
              <dt>Employment</dt><dd>{{ a.applicant.employmentType | humanize }} · {{ a.applicant.employerName ?? a.applicant.businessName }}</dd>
              <dt>Monthly income</dt><dd>{{ a.applicant.monthlyIncome | inr }}</dd>
              <dt>Created</dt><dd>{{ a.summary.createdAt | date: 'dd MMM yyyy, h:mm a' }}</dd>
              @if (a.summary.submittedAt) {
                <dt>Submitted</dt><dd>{{ a.summary.submittedAt | date: 'dd MMM yyyy, h:mm a' }}</dd>
              }
            </dl>

            @if (a.gold; as g) {
              <h3 style="margin-top: 1.25rem">Gold pledge</h3>
              <dl class="kv">
                <dt>Status</dt><dd><nbfc-status [value]="g.status" /></dd>
                <dt>Net weight</dt><dd>{{ g.totalNetWeightGrams | number: '1.0-3' }} g</dd>
                @if (g.valuationAmount !== null) {
                  <dt>Valuation</dt><dd>{{ g.valuationAmount | inr }} ({{ g.branchCode }})</dd>
                }
              </dl>
            }

            @if (canWithdraw()) {
              <div class="actions">
                @if (!confirmWithdraw()) {
                  <button type="button" class="btn btn-ghost" (click)="confirmWithdraw.set(true)">Withdraw application</button>
                } @else {
                  <span class="muted">Withdraw this application? This cannot be undone.</span>
                  <button type="button" class="btn btn-secondary btn-sm" (click)="confirmWithdraw.set(false)">Keep</button>
                  <button type="button" class="btn btn-danger btn-sm" [disabled]="busy()" (click)="withdraw()">Withdraw</button>
                }
              </div>
            }
          </section>

          <section class="card">
            <h3>History</h3>
            <ol class="timeline">
              @for (h of history(); track h.changedAt + h.toStatus) {
                <li>
                  <div><nbfc-status [value]="h.toStatus" /></div>
                  <div class="muted" style="font-size: .8rem">{{ h.changedAt | date: 'dd MMM yyyy, h:mm a' }} · {{ h.changedBy }}</div>
                  @if (h.reason) {
                    <div style="font-size: .85rem">{{ h.reason }}</div>
                  }
                </li>
              }
            </ol>
          </section>
        </div>
      }
    </main>
  `,
})
export class ApplicationDetailPage {
  private readonly loans = inject(LoansApi);
  private readonly toasts = inject(ToastService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly readiness = inject(ReadinessService);

  /** Bound from the :id route parameter (withComponentInputBinding). */
  readonly id = input.required<string>();

  protected readonly app = signal<ApplicationDetailDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly actionError = signal<ApiError | null>(null);
  protected readonly busy = signal(false);
  protected readonly declining = signal(false);
  protected readonly confirmWithdraw = signal(false);
  protected kfsRead = false;
  protected declineReason = '';

  protected readonly steps = computed(() => (this.app() ? trackerSteps(this.app()!) : []));
  protected readonly message = computed(() => (this.app() ? statusMessage(this.app()!.summary.status) : ''));
  protected readonly history = computed(() => [...(this.app()?.history ?? [])].reverse());
  protected readonly docs = signal<ApplicationDocumentsDto | null>(null);
  private readonly documentsPanel = viewChild(ApplicationDocumentsPanel);
  protected readonly showDocuments = computed(() => !!this.app() && DOCUMENT_STAGES.has(this.app()!.summary.status));
  protected readonly rejected = (r: DocumentRequirementDto) => r.document?.status === 'Rejected';
  /** For Rejected / Cancelled: the status it was in when it stopped (tells the panel which checks ran). */
  protected readonly stoppedAt = computed(() => {
    const a = this.app();
    return a ? (this.history().find((h) => h.toStatus === a.summary.status)?.fromStatus ?? null) : null;
  });
  protected readonly polling = computed(() => !!this.app() && IN_PROGRESS.has(this.app()!.summary.status));
  protected readonly canWithdraw = computed(() => !!this.app() && WITHDRAWABLE.has(this.app()!.summary.status));

  constructor() {
    effect(() => {
      this.id();
      this.reload();
    });
    // Poll only while the saga is working; stops by itself once the status settles.
    interval(TICK_MS)
      .pipe(
        filter((tick) => FAST.has(this.app()?.summary.status ?? '') || tick % SLOW_EVERY === 0),
        filter(() => this.polling() && document.visibilityState === 'visible' && !this.busy()),
        switchMap(() => this.loans.get(this.id()).pipe(catchError(() => EMPTY))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((a) => this.setApp(a));
  }

  reload(): void {
    this.error.set(null);
    this.loans.get(this.id()).subscribe({
      next: (a) => this.setApp(a),
      error: (e: ApiError) => this.error.set(e),
    });
  }

  submitDraft(): void {
    this.run(this.loans.submit(this.id()), 'Application submitted.');
  }

  withdraw(): void {
    this.run(this.loans.withdraw(this.id()), 'Application withdrawn.');
  }

  accept(): void {
    this.run(this.loans.acceptSanction(this.id()), 'Offer accepted. Disbursal to your bank account has started.', true);
  }

  decline(): void {
    this.run(this.loans.declineSanction(this.id(), this.declineReason.trim()), 'Offer declined.', true);
  }

  private setApp(a: ApplicationDetailDto): void {
    const before = this.app()?.summary.status;
    this.app.set(a);
    // Each poll also picks up an officer's verify / reject decisions on the documents.
    if (before === a.summary.status && a.summary.status !== 'Draft') this.documentsPanel()?.reload();
    if (before && before !== a.summary.status) this.toasts.info(`Status updated: ${statusMessage(a.summary.status)}`);
    if (a.summary.status === 'Draft' && !this.readiness.current()) this.readiness.load().subscribe();
  }

  private run(action: Observable<unknown>, success: string, reloadAfter = false): void {
    this.busy.set(true);
    this.actionError.set(null);
    action.subscribe({
      next: (result) => {
        this.busy.set(false);
        this.declining.set(false);
        this.confirmWithdraw.set(false);
        this.toasts.success(success);
        if (reloadAfter || !isDetail(result)) this.reload();
        else this.app.set(result);
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        this.actionError.set(e);
      },
    });
  }
}

function isDetail(x: unknown): x is ApplicationDetailDto {
  return !!x && typeof x === 'object' && 'summary' in x;
}
