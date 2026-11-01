import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiError, DisbursementsApi, ErrorAlert, InrPipe, LoanAccountDto, LoanAccountPanel, Spinner, StatusBadge } from '@nbfc/shared';

/** The customer's disbursed loans: one card per loan account, with the payout and the full EMI schedule. */
@Component({
  selector: 'mfe-my-loans',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, DatePipe, DecimalPipe, InrPipe, StatusBadge, Spinner, ErrorAlert, LoanAccountPanel],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>My loans</h1>
          <p class="muted">Active loan accounts, disbursement details and your EMI schedule.</p>
        </div>
      </header>

      <nbfc-error [error]="error()" />

      @if (loading()) {
        <nbfc-spinner />
      } @else if (accounts().length === 0 && !error()) {
        <div class="card empty">
          <h3>No loans yet</h3>
          <p>Once you accept a sanction offer and the money is credited, your loan account and EMI schedule appear here.</p>
          <a class="btn btn-secondary" routerLink="..">View my applications</a>
        </div>
      } @else {
        <div class="table-wrap" style="margin-bottom: 1rem">
          <table class="table">
            <thead>
              <tr>
                <th>Loan account</th><th>Application</th><th class="num">Principal</th><th class="num">EMI</th>
                <th class="num">Rate</th><th>First due</th><th>Status</th><th></th>
              </tr>
            </thead>
            <tbody>
              @for (a of accounts(); track a.id) {
                <tr>
                  <td class="mono">{{ a.loanAccountNumber }}</td>
                  <td><a class="mono" [routerLink]="['..', a.applicationId]">{{ a.applicationNumber }}</a></td>
                  <td class="num">{{ a.principal | inr }}</td>
                  <td class="num">{{ a.installmentAmount | inr: 'paise' }}</td>
                  <td class="num">{{ a.interestRateAnnual | number: '1.2-2' }}%</td>
                  <td class="nowrap">{{ a.firstDueDate ? (a.firstDueDate | date: 'dd MMM yyyy') : '—' }}</td>
                  <td><nbfc-status [value]="a.status" /></td>
                  <td class="right">
                    <button type="button" class="btn btn-sm" [class.btn-primary]="selected() === a.applicationId"
                      [class.btn-secondary]="selected() !== a.applicationId" (click)="selected.set(a.applicationId)">
                      Schedule
                    </button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>

        @if (selected(); as id) {
          <nbfc-loan-account [applicationId]="id" />
        }
      }
    </main>
  `,
})
export class MyLoansPage implements OnInit {
  private readonly api = inject(DisbursementsApi);

  protected readonly accounts = signal<LoanAccountDto[]>([]);
  protected readonly selected = signal<string | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<ApiError | null>(null);

  ngOnInit(): void {
    this.api.mine().subscribe({
      next: (list) => {
        // A failed payout leaves a cancelled account behind; only show loans that were actually opened.
        const opened = list.filter((a) => a.status !== 'Cancelled');
        this.accounts.set(opened);
        this.selected.set(opened.find((a) => a.status === 'Active')?.applicationId ?? null);
        this.loading.set(false);
      },
      error: (e: ApiError) => {
        this.error.set(e);
        this.loading.set(false);
      },
    });
  }
}
