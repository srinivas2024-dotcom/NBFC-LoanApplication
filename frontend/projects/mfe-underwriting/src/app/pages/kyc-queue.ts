import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { filter, interval } from 'rxjs';
import { ApiError, ErrorAlert, HumanizePipe, KycApi, KycCaseDto, PagedResult, Paginator, Spinner, StatusBadge } from '@nbfc/shared';

const REFRESH_MS = 30_000;

/**
 * Manual KYC queue. Cases land here when the automated PAN / Aadhaar / CKYC / name-match / age checks are
 * inconclusive; the linked loan application waits in "KYC manual review" until a Loan Officer decides.
 */
@Component({
  selector: 'mfe-kyc-queue',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, DatePipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert, Paginator],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>KYC reviews</h1>
          <p class="muted">Identity checks the automated verification could not settle. Approving resumes the loan's credit check.</p>
        </div>
        <button type="button" class="btn btn-secondary btn-sm" (click)="load()">Refresh</button>
      </header>

      <div class="filters">
        <label class="field">
          <span>Status</span>
          <select [ngModel]="status()" (ngModelChange)="status.set($event); page.set(1)">
            <option value="ManualReview">Awaiting review</option>
            <option value="Verified">Verified</option>
            <option value="Rejected">Rejected</option>
            <option value="">All</option>
          </select>
        </label>
      </div>

      <nbfc-error [error]="error()" />

      @if (!result() && !error()) {
        <nbfc-spinner />
      } @else if (result(); as r) {
        @if (r.items.length === 0) {
          <div class="card empty">
            <h3>Nothing to review</h3>
            <p>No KYC cases match this filter. New cases appear automatically.</p>
          </div>
        } @else {
          <div class="table-wrap">
            <table class="table">
              <thead>
                <tr><th>Customer</th><th>Trigger</th><th>Checks</th><th>Status</th><th>Started</th><th></th></tr>
              </thead>
              <tbody>
                @for (k of r.items; track k.id) {
                  <tr>
                    <td>
                      <a [routerLink]="[k.id]">{{ k.customerName }}</a>
                      <div class="muted mono" style="font-size: .8rem">{{ k.customerNumber }}</div>
                    </td>
                    <td>{{ k.triggeredBy === 'Saga' ? 'Loan application' : 'Customer' }}</td>
                    <td>
                      @for (c of k.checks; track c.checkType) {
                        <span class="badge" [class]="'badge badge-' + tone(c.status)" style="margin: 0 .25rem .25rem 0" [title]="c.detail ?? ''">
                          {{ c.checkType | humanize }}: {{ c.status }}
                        </span>
                      }
                    </td>
                    <td><nbfc-status [value]="k.status" /></td>
                    <td class="nowrap">{{ k.startedAt | date: 'dd MMM, h:mm a' }}</td>
                    <td class="right">
                      <a class="btn btn-sm" [class]="k.status === 'ManualReview' ? 'btn btn-sm btn-primary' : 'btn btn-sm btn-secondary'" [routerLink]="[k.id]">
                        {{ k.status === 'ManualReview' ? 'Review' : 'View' }}
                      </a>
                    </td>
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
export class KycQueuePage {
  private readonly kyc = inject(KycApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly pageSize = 20;
  protected readonly status = signal('ManualReview');
  protected readonly page = signal(1);
  protected readonly result = signal<PagedResult<KycCaseDto> | null>(null);
  protected readonly error = signal<ApiError | null>(null);

  constructor() {
    effect(() => {
      this.status();
      this.page();
      untracked(() => this.load());
    });
    interval(REFRESH_MS)
      .pipe(filter(() => document.visibilityState === 'visible'), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load(true));
  }

  protected tone(status: string): string {
    return status === 'Passed' ? 'success' : status === 'Failed' || status === 'Error' ? 'danger' : 'warn';
  }

  load(silent = false): void {
    if (!silent) this.error.set(null);
    this.kyc.cases({ status: this.status() || 'All', page: this.page(), pageSize: this.pageSize }).subscribe({
      next: (r) => this.result.set(r),
      error: (e: ApiError) => {
        if (!silent) this.error.set(e);
      },
    });
  }
}
