import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiError, ApplicationSummaryDto, ErrorAlert, HumanizePipe, InrPipe, LoansApi, Spinner, StatusBadge } from '@nbfc/shared';

@Component({
  selector: 'mfe-my-applications',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, DatePipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>My loan applications</h1>
          <p class="muted">Track every application from submission to disbursal.</p>
        </div>
        <a class="btn btn-primary" routerLink="new">+ Apply for a loan</a>
      </header>

      <nbfc-error [error]="error()" />

      @if (loading()) {
        <nbfc-spinner />
      } @else if (apps().length === 0 && !error()) {
        <div class="card empty">
          <h3>No applications yet</h3>
          <p>Personal, business and gold loans with transparent pricing. It takes about 5 minutes.</p>
          <a class="btn btn-primary" routerLink="new">Start an application</a>
        </div>
      } @else {
        <div class="table-wrap">
          <table class="table">
            <thead>
              <tr>
                <th>Application</th>
                <th>Product</th>
                <th class="num">Amount</th>
                <th class="num">Tenure</th>
                <th>Status</th>
                <th>Created</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (a of apps(); track a.id) {
                <tr>
                  <td><a class="mono" [routerLink]="a.id">{{ a.applicationNumber }}</a></td>
                  <td>{{ a.productType | humanize }} <span class="muted">({{ a.productCode }})</span></td>
                  <td class="num">{{ a.requestedAmount | inr }}</td>
                  <td class="num">{{ a.tenureMonths }} mo</td>
                  <td>
                    <nbfc-status [value]="a.status" />
                    @if (a.statusReason) {
                      <div class="muted" style="font-size: .8rem">{{ a.statusReason }}</div>
                    }
                  </td>
                  <td class="nowrap">{{ a.createdAt | date: 'dd MMM yyyy' }}</td>
                  <td class="right">
                    <a class="btn btn-sm" [class]="a.status === 'Draft' || a.status === 'Sanctioned' ? 'btn btn-sm btn-primary' : 'btn btn-sm btn-secondary'" [routerLink]="a.id">
                      {{ a.status === 'Draft' ? 'Continue' : a.status === 'Sanctioned' ? 'Review offer' : 'Track' }}
                    </a>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </main>
  `,
})
export class MyApplicationsPage implements OnInit {
  private readonly loans = inject(LoansApi);

  protected readonly apps = signal<ApplicationSummaryDto[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<ApiError | null>(null);

  ngOnInit(): void {
    this.loans.mine().subscribe({
      next: (list) => {
        this.apps.set([...list].sort((a, b) => b.createdAt.localeCompare(a.createdAt)));
        this.loading.set(false);
      },
      error: (e: ApiError) => {
        this.error.set(e);
        this.loading.set(false);
      },
    });
  }
}
