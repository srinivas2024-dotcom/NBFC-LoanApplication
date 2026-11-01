import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { catchError, of } from 'rxjs';
import { DisbursementsApi } from '../api/apis';
import { ApiError } from '../http/api-error';
import { LoanAccountDto, ScheduleDto } from '../models';
import { HumanizePipe, InrPipe } from './formatting';
import { ErrorAlert, Spinner, StatusBadge } from './widgets';

const PREVIEW_ROWS = 6;

/**
 * Loan account opened by the Disbursement service: payout (UTR, beneficiary) and the EMI schedule generated in the
 * same transaction as the successful payout. Used by the customer status page and the staff application view.
 */
@Component({
  selector: 'nbfc-loan-account',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, DecimalPipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert],
  template: `
    @if (loading()) {
      <nbfc-spinner label="Loading loan account…" />
    } @else if (account(); as acc) {
      <section class="card">
        <div class="card-title">
          <h2>Loan account · <span class="mono">{{ acc.loanAccountNumber }}</span></h2>
          <nbfc-status [value]="acc.status" />
        </div>
        <div class="grid grid-4">
          <div class="stat"><span class="stat-label">Principal</span><span class="stat-value">{{ acc.principal | inr }}</span></div>
          <div class="stat">
            <span class="stat-label">{{ acc.repaymentType === 'Emi' ? 'Monthly EMI' : 'Monthly interest' }}</span>
            <span class="stat-value">{{ acc.installmentAmount | inr: 'paise' }}</span>
          </div>
          <div class="stat"><span class="stat-label">Interest rate</span><span class="stat-value">{{ acc.interestRateAnnual | number: '1.2-2' }}%</span><span class="stat-sub">p.a., reducing balance</span></div>
          <div class="stat">
            <span class="stat-label">First EMI due</span>
            <span class="stat-value">{{ acc.firstDueDate ? (acc.firstDueDate | date: 'dd MMM yyyy') : '—' }}</span>
            @if (acc.maturityDate) { <span class="stat-sub">last on {{ acc.maturityDate | date: 'dd MMM yyyy' }}</span> }
          </div>
        </div>

        @if (acc.disbursement; as d) {
          <h3 style="margin-top: 1.25rem">Disbursement</h3>
          <dl class="kv">
            <dt>Status</dt><dd><nbfc-status [value]="d.status" /></dd>
            <dt>Amount credited</dt><dd>{{ d.amount | inr: 'paise' }} <span class="muted">(processing fee + GST {{ acc.processingFeeDeducted | inr: 'paise' }} deducted)</span></dd>
            <dt>Paid to</dt><dd>{{ d.beneficiaryName ?? '—' }} · {{ d.beneficiaryAccountMasked ?? '—' }} · {{ d.ifsc ?? '—' }}</dd>
            <dt>Mode / UTR</dt><dd>{{ d.mode }} · <span class="mono">{{ d.utr ?? '—' }}</span></dd>
            @if (d.completedAt) { <dt>Completed</dt><dd>{{ d.completedAt | date: 'dd MMM yyyy, h:mm a' }}</dd> }
            @if (d.failureReason) { <dt>Failure</dt><dd style="color: var(--danger)">{{ d.failureReason }}</dd> }
          </dl>
        }

        @if (schedule(); as s) {
          <div class="row-between" style="margin-top: 1.25rem">
            <h3 style="margin: 0">Repayment schedule</h3>
            <span class="muted" style="font-size: .85rem">{{ s.method | humanize }} · v{{ s.version }} · generated {{ s.generatedAt | date: 'dd MMM yyyy' }}</span>
          </div>
          <div class="grid grid-3" style="margin: .75rem 0">
            <div class="stat"><span class="stat-label">Total principal</span><strong>{{ s.totalPrincipal | inr: 'paise' }}</strong></div>
            <div class="stat"><span class="stat-label">Total interest</span><strong>{{ s.totalInterest | inr: 'paise' }}</strong></div>
            <div class="stat"><span class="stat-label">Total repayable</span><strong>{{ s.totalAmount | inr: 'paise' }}</strong></div>
          </div>
          <div class="table-wrap">
            <table class="table">
              <caption class="muted" style="caption-side: bottom; padding: .5rem; font-size: .8rem">
                Showing {{ rows().length }} of {{ s.installments.length }} instalments
              </caption>
              <thead>
                <tr>
                  <th class="num">#</th><th>Due date</th><th class="num">Opening</th><th class="num">Principal</th>
                  <th class="num">Interest</th><th class="num">Instalment</th><th class="num">Closing</th><th>Status</th>
                </tr>
              </thead>
              <tbody>
                @for (i of rows(); track i.installmentNo) {
                  <tr>
                    <td class="num">{{ i.installmentNo }}</td>
                    <td class="nowrap">{{ i.dueDate | date: 'dd MMM yyyy' }}</td>
                    <td class="num">{{ i.openingBalance | inr: 'paise' }}</td>
                    <td class="num">{{ i.principal | inr: 'paise' }}</td>
                    <td class="num">{{ i.interest | inr: 'paise' }}</td>
                    <td class="num"><strong>{{ i.amount | inr: 'paise' }}</strong></td>
                    <td class="num">{{ i.closingBalance | inr: 'paise' }}</td>
                    <td><nbfc-status [value]="i.status" /></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (s.installments.length > previewRows) {
            <div class="actions">
              <button type="button" class="btn btn-ghost btn-sm" (click)="showAll.set(!showAll())">
                {{ showAll() ? 'Show fewer' : 'Show all ' + s.installments.length + ' instalments' }}
              </button>
            </div>
          }
        } @else if (acc.status === 'Active') {
          <nbfc-error [error]="scheduleError()" />
        }
      </section>
    } @else if (pendingMessage()) {
      <section class="card"><p class="muted" style="margin: 0">{{ pendingMessage() }}</p></section>
    } @else {
      <nbfc-error [error]="error()" />
    }
  `,
})
export class LoanAccountPanel {
  private readonly api = inject(DisbursementsApi);

  readonly applicationId = input.required<string>();
  /** The application status; a change (e.g. DisbursementPending → Disbursed) reloads the account. */
  readonly applicationStatus = input<string | null>(null);

  protected readonly previewRows = PREVIEW_ROWS;
  protected readonly loading = signal(true);
  protected readonly account = signal<LoanAccountDto | null>(null);
  protected readonly schedule = signal<ScheduleDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly scheduleError = signal<ApiError | null>(null);
  protected readonly showAll = signal(false);

  protected readonly rows = computed(() => {
    const items = this.schedule()?.installments ?? [];
    return this.showAll() ? items : items.slice(0, PREVIEW_ROWS);
  });

  /** No account yet is expected while the payout is being set up, so say so instead of showing a 404. */
  protected readonly pendingMessage = computed(() =>
    !this.account() && this.error()?.status === 404
      ? this.applicationStatus() === 'DisbursementPending'
        ? 'The loan account is being opened and the payout initiated. This page updates automatically.'
        : 'No loan account has been opened for this application.'
      : null,
  );

  constructor() {
    effect(() => {
      const id = this.applicationId();
      this.applicationStatus();
      untracked(() => this.load(id));
    });
  }

  private load(applicationId: string): void {
    this.error.set(null);
    this.scheduleError.set(null);
    this.api.byApplication(applicationId).subscribe({
      next: (acc) => {
        this.account.set(acc);
        this.loading.set(false);
        if (acc.status !== 'Active' && acc.status !== 'Closed') return;
        this.api
          .schedule(acc.id)
          .pipe(catchError((e: ApiError) => (this.scheduleError.set(e), of(null))))
          .subscribe((s) => this.schedule.set(s));
      },
      error: (e: ApiError) => {
        this.account.set(null);
        this.error.set(e);
        this.loading.set(false);
      },
    });
  }
}
