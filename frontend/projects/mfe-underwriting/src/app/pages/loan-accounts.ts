import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiError, DisbursementsApi, ErrorAlert, InrPipe, LoanAccountDto, PagedResult, Paginator, Spinner, StatusBadge } from '@nbfc/shared';

/** Back-office view of loan accounts opened by the Disbursement service, with payout status and UTR. */
@Component({
  selector: 'mfe-loan-accounts',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, DatePipe, DecimalPipe, InrPipe, StatusBadge, Spinner, ErrorAlert, Paginator],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>Loan accounts</h1>
          <p class="muted">Disbursed loans and their payouts. Open an application to see its EMI schedule.</p>
        </div>
        <button type="button" class="btn btn-secondary btn-sm" (click)="load()">Refresh</button>
      </header>

      <div class="filters">
        <label class="field">
          <span>Status</span>
          <select [ngModel]="status()" (ngModelChange)="status.set($event); page.set(1)">
            <option value="">All</option>
            <option value="Active">Active</option>
            <option value="Cancelled">Cancelled (payout failed)</option>
            <option value="Closed">Closed</option>
          </select>
        </label>
      </div>

      <nbfc-error [error]="error()" />

      @if (!result() && !error()) {
        <nbfc-spinner />
      } @else if (result(); as r) {
        @if (r.items.length === 0) {
          <div class="card empty"><h3>No loan accounts</h3><p>Accounts open when a sanctioned loan is disbursed.</p></div>
        } @else {
          <div class="table-wrap">
            <table class="table">
              <thead>
                <tr>
                  <th>Loan account</th><th>Application</th><th>Product</th><th class="num">Principal</th><th class="num">EMI</th>
                  <th class="num">Rate</th><th class="num">Tenure</th><th>Payout</th><th>Disbursed</th><th>Status</th>
                </tr>
              </thead>
              <tbody>
                @for (a of r.items; track a.id) {
                  <tr>
                    <td class="mono">{{ a.loanAccountNumber }}</td>
                    <td><a class="mono" [routerLink]="['/review/applications', a.applicationId]">{{ a.applicationNumber }}</a></td>
                    <td>{{ a.productCode }}</td>
                    <td class="num">{{ a.principal | inr }}</td>
                    <td class="num">{{ a.installmentAmount | inr: 'paise' }}</td>
                    <td class="num">{{ a.interestRateAnnual | number: '1.2-2' }}%</td>
                    <td class="num">{{ a.tenureMonths }} mo</td>
                    <td>
                      @if (a.disbursement; as d) {
                        <nbfc-status [value]="d.status" />
                        <div class="mono muted" style="font-size: .8rem">{{ d.utr ?? d.failureReason ?? '' }}</div>
                      } @else { — }
                    </td>
                    <td class="nowrap">{{ a.disbursedAt ? (a.disbursedAt | date: 'dd MMM yyyy') : '—' }}</td>
                    <td><nbfc-status [value]="a.status" /></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <nbfc-paginator [page]="page()" [pageSize]="pageSize" [totalCount]="r.totalCount" (pageChange)="page.set($event)" />
        }
      }
    </main>
  `,
})
export class LoanAccountsPage {
  private readonly api = inject(DisbursementsApi);

  protected readonly pageSize = 20;
  protected readonly status = signal('');
  protected readonly page = signal(1);
  protected readonly result = signal<PagedResult<LoanAccountDto> | null>(null);
  protected readonly error = signal<ApiError | null>(null);

  constructor() {
    effect(() => {
      this.status();
      this.page();
      untracked(() => this.load());
    });
  }

  load(): void {
    this.error.set(null);
    this.api.list({ status: this.status() || undefined, page: this.page(), pageSize: this.pageSize }).subscribe({
      next: (r) => this.result.set(r),
      error: (e: ApiError) => this.error.set(e),
    });
  }
}
