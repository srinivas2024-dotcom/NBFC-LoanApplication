import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { debounceTime, distinctUntilChanged, skip } from 'rxjs';
import {
  ApiError,
  ApplicationStatus,
  ApplicationSummaryDto,
  ErrorAlert,
  HumanizePipe,
  InrPipe,
  LoansApi,
  PagedResult,
  Paginator,
  ProductDto,
  Spinner,
  StatusBadge,
} from '@nbfc/shared';

const STATUSES: ApplicationStatus[] = [
  'Draft', 'Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview',
  'Sanctioned', 'DisbursementPending', 'Disbursed', 'Rejected', 'Cancelled',
];

/** Staff search across all applications (any status), e.g. to find gold loans awaiting valuation. */
@Component({
  selector: 'mfe-applications-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, DatePipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert, Paginator],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>All applications</h1>
          <p class="muted">Search by application number. Gold loans need branch valuation before the credit check.</p>
        </div>
      </header>

      <div class="filters">
        <label class="field" style="flex: 1; min-width: 220px">
          <span>Search</span>
          <input type="search" [ngModel]="search()" (ngModelChange)="search.set($event)" placeholder="LA-2026-000123" />
        </label>
        <label class="field">
          <span>Status</span>
          <select [ngModel]="status()" (ngModelChange)="status.set($event); page.set(1)">
            <option value="">All statuses</option>
            @for (s of statuses; track s) { <option [value]="s">{{ s | humanize }}</option> }
          </select>
        </label>
        <label class="field">
          <span>Product</span>
          <select [ngModel]="productCode()" (ngModelChange)="productCode.set($event); page.set(1)">
            <option value="">All products</option>
            @for (p of products(); track p.code) { <option [value]="p.code">{{ p.name }}</option> }
          </select>
        </label>
      </div>

      <nbfc-error [error]="error()" />
      @if (!result() && !error()) {
        <nbfc-spinner />
      } @else if (result(); as r) {
        @if (r.items.length === 0) {
          <div class="card empty"><h3>No applications found</h3><p>Try different filters.</p></div>
        } @else {
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Application</th><th>Product</th><th class="num">Amount</th><th class="num">Tenure</th><th>Grade</th><th>Status</th><th>Submitted</th></tr></thead>
              <tbody>
                @for (a of r.items; track a.id) {
                  <tr>
                    <td><a class="mono" [routerLink]="a.id">{{ a.applicationNumber }}</a></td>
                    <td>{{ a.productCode }} <span class="muted">· {{ a.productType | humanize }}</span></td>
                    <td class="num">{{ a.requestedAmount | inr }}</td>
                    <td class="num">{{ a.tenureMonths }} mo</td>
                    <td>{{ a.riskGrade ?? '—' }}</td>
                    <td><nbfc-status [value]="a.status" /></td>
                    <td class="nowrap">{{ (a.submittedAt | date: 'dd MMM yyyy') ?? '—' }}</td>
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
export class ApplicationsListPage {
  private readonly loans = inject(LoansApi);

  protected readonly statuses = STATUSES;
  protected readonly pageSize = 20;
  protected readonly search = signal('');
  protected readonly status = signal('');
  protected readonly productCode = signal('');
  protected readonly page = signal(1);
  private readonly debouncedSearch = signal('');

  protected readonly products = signal<ProductDto[]>([]);
  protected readonly result = signal<PagedResult<ApplicationSummaryDto> | null>(null);
  protected readonly error = signal<ApiError | null>(null);

  constructor() {
    this.loans.products().subscribe({ next: (p) => this.products.set(p), error: () => undefined });

    toObservable(this.search)
      .pipe(skip(1), debounceTime(350), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe((s) => {
        this.page.set(1);
        this.debouncedSearch.set(s.trim());
      });

    effect(() => {
      const q = { search: this.debouncedSearch(), status: this.status(), productCode: this.productCode(), page: this.page(), pageSize: this.pageSize };
      untracked(() => {
        this.error.set(null);
        this.loans.list(q).subscribe({ next: (r) => this.result.set(r), error: (e: ApiError) => this.error.set(e) });
      });
    });
  }
}
