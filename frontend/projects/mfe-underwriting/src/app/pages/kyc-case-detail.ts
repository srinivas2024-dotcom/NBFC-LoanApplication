import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiError, AuthService, ErrorAlert, HumanizePipe, KycApi, KycCaseDto, Spinner, StatusBadge, ToastService } from '@nbfc/shared';

/** One KYC case: every automated check with its provider reference, and the Loan Officer's approve / reject decision. */
@Component({
  selector: 'mfe-kyc-case-detail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, DatePipe, DecimalPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert],
  template: `
    <main class="page">
      <div class="breadcrumb"><a routerLink="/review/kyc">KYC reviews</a> / {{ kycCase()?.customerName ?? '…' }}</div>
      <nbfc-error [error]="error()" />
      @if (!kycCase() && !error()) {
        <nbfc-spinner />
      }

      @if (kycCase(); as k) {
        <header class="page-header">
          <div>
            <h1 class="row">{{ k.customerName }} <nbfc-status [value]="k.status" /></h1>
            <p class="muted">
              <span class="mono">{{ k.customerNumber }}</span> · started {{ k.startedAt | date: 'dd MMM yyyy, h:mm a' }} ·
              {{ k.triggeredBy === 'Saga' ? 'triggered by a loan application' : 'requested by the customer' }}
            </p>
          </div>
          @if (k.loanApplicationId) {
            <a class="btn btn-secondary btn-sm" [routerLink]="['/review/applications', k.loanApplicationId]">Open loan application</a>
          }
        </header>

        <div class="split">
          <section class="card">
            <h2>Automated checks</h2>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Check</th><th>Result</th><th class="num">Score</th><th>Detail</th><th>Provider / reference</th></tr></thead>
                <tbody>
                  @for (c of k.checks; track c.checkType) {
                    <tr>
                      <td><strong>{{ c.checkType | humanize }}</strong></td>
                      <td><nbfc-status [value]="c.status" /></td>
                      <td class="num">{{ c.score === null ? '—' : (c.score | number: '1.0-2') }}</td>
                      <td>{{ c.detail ?? '—' }}</td>
                      <td><span class="muted">{{ c.provider }}</span><div class="mono" style="font-size: .8rem">{{ c.providerReference }}</div></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            @if (attention().length) {
              <div class="alert alert-warn" style="margin: 1rem 0 0">
                Needs attention: {{ attention().join(', ') }}. Verify against the original documents before deciding.
              </div>
            }
          </section>

          <aside class="stack">
            @if (k.status === 'ManualReview') {
              <section class="card">
                <h3>Decision</h3>
                @if (canDecide()) {
                  <nbfc-error [error]="actionError()" />
                  <label class="field">
                    <span>Reason (recorded in the audit trail and sent to the customer if rejected)</span>
                    <textarea [(ngModel)]="reason" maxlength="500" rows="4" placeholder="e.g. Name variation verified against Aadhaar e-KYC XML"></textarea>
                    <small class="hint">{{ reason.trim().length }}/500 · at least 5 characters</small>
                  </label>
                  <div class="actions">
                    <button type="button" class="btn btn-danger" [disabled]="busy() || reason.trim().length < 5" (click)="decide(false)">Reject KYC</button>
                    <button type="button" class="btn btn-success" [disabled]="busy() || reason.trim().length < 5" (click)="decide(true)">Approve KYC</button>
                  </div>
                  <p class="muted" style="font-size: .8rem; margin: .75rem 0 0">
                    Approving marks the customer KYC-verified and starts the credit check. Rejecting closes the linked application.
                  </p>
                } @else {
                  <p class="muted" style="margin: 0">Only a Loan Officer can decide KYC cases.</p>
                }
              </section>
            } @else {
              <section class="card">
                <h3>Outcome</h3>
                <dl class="kv">
                  <dt>Status</dt><dd><nbfc-status [value]="k.status" /></dd>
                  @if (k.completedAt) { <dt>Completed</dt><dd>{{ k.completedAt | date: 'dd MMM yyyy, h:mm a' }}</dd> }
                  <dt>Decided by</dt><dd>{{ k.reviewedBy ? 'Loan Officer' : 'Automated checks' }}</dd>
                  @if (k.decisionReason) { <dt>Reason</dt><dd>{{ k.decisionReason }}</dd> }
                </dl>
              </section>
            }
          </aside>
        </div>
      }
    </main>
  `,
})
export class KycCaseDetailPage {
  private readonly kyc = inject(KycApi);
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);

  readonly id = input.required<string>();

  protected readonly kycCase = signal<KycCaseDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly actionError = signal<ApiError | null>(null);
  protected readonly busy = signal(false);
  protected reason = '';

  protected readonly canDecide = computed(() => this.auth.hasAnyRole('LoanOfficer'));
  protected readonly attention = computed(() =>
    (this.kycCase()?.checks ?? []).filter((c) => c.status !== 'Passed').map((c) => `${c.checkType} (${c.status.toLowerCase()})`),
  );

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => {
        this.error.set(null);
        this.kyc.case(id).subscribe({ next: (k) => this.kycCase.set(k), error: (e: ApiError) => this.error.set(e) });
      });
    });
  }

  decide(approve: boolean): void {
    this.busy.set(true);
    this.actionError.set(null);
    this.kyc.decide(this.id(), { approve, reason: this.reason.trim() }).subscribe({
      next: (k) => {
        this.busy.set(false);
        this.kycCase.set(k);
        this.toasts.success(approve ? 'KYC approved. The credit check has started.' : 'KYC rejected.');
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        this.actionError.set(e);
      },
    });
  }
}
