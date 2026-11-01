import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { ApiError, ApplicationStatus, DashboardDto, ErrorAlert, humanize, InrPipe, LoansApi, Spinner } from '@nbfc/shared';

interface Bar {
  key: string;
  label: string;
  value: number;
  pct: number;
}

/** Pipeline order, so the status breakdown reads like the loan journey rather than by size. */
const STATUS_ORDER: ApplicationStatus[] = [
  'Draft', 'Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview',
  'Sanctioned', 'DisbursementPending', 'Disbursed', 'Rejected', 'Cancelled',
];

function toBars(source: Record<string, number>, order?: string[]): Bar[] {
  const keys = order ? [...order.filter((k) => k in source), ...Object.keys(source).filter((k) => !order.includes(k))] : Object.keys(source);
  const max = Math.max(1, ...keys.map((k) => source[k] ?? 0));
  const rows = keys.map((k) => ({ key: k, label: humanize(k), value: source[k] ?? 0, pct: ((source[k] ?? 0) / max) * 100 }));
  return order ? rows : rows.sort((a, b) => b.value - a.value);
}

/**
 * Portfolio dashboard (Admin, Credit Manager). KPIs are stat tiles; the two breakdowns are single-series
 * magnitude bars in one hue with direct value labels, plus a table view for screen readers / exact numbers.
 */
@Component({
  selector: 'mfe-dashboard-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DecimalPipe, InrPipe, Spinner, ErrorAlert],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>Portfolio dashboard</h1>
          <p class="muted">All applications to date. Amounts in ₹.</p>
        </div>
        <div class="row">
          <div class="segmented" role="radiogroup" aria-label="View">
            <label><input type="radio" name="view" [checked]="view() === 'chart'" (change)="view.set('chart')" />Chart</label>
            <label><input type="radio" name="view" [checked]="view() === 'table'" (change)="view.set('table')" />Table</label>
          </div>
          <button type="button" class="btn btn-secondary btn-sm" (click)="load()">Refresh</button>
        </div>
      </header>

      <nbfc-error [error]="error()" />
      @if (!data() && !error()) {
        <nbfc-spinner />
      }

      @if (data(); as d) {
        <section class="grid grid-4" style="margin-bottom: 1rem">
          <div class="card stat">
            <span class="stat-label">Applications</span>
            <span class="stat-value">{{ d.totalApplications | number }}</span>
            <span class="stat-sub">{{ inFlight() | number }} in progress</span>
          </div>
          <div class="card stat">
            <span class="stat-label">Requested</span>
            <span class="stat-value">{{ d.totalRequested | inr: 'compact' }}</span>
            <span class="stat-sub">{{ d.totalRequested | inr }}</span>
          </div>
          <div class="card stat">
            <span class="stat-label">Sanctioned</span>
            <span class="stat-value">{{ d.totalSanctioned | inr: 'compact' }}</span>
            <span class="stat-sub">disbursed {{ d.totalDisbursed | inr: 'compact' }}</span>
          </div>
          <div class="card stat">
            <span class="stat-label">Approval rate</span>
            <span class="stat-value">{{ d.approvalRatePct | number: '1.0-1' }}%</span>
            <span class="stat-sub">of decided applications</span>
          </div>
        </section>

        <section class="grid grid-2">
          @for (panel of panels(); track panel.title) {
            <div class="card">
              <div class="card-title">
                <h2>{{ panel.title }}</h2>
                <span class="muted">{{ panel.total | number }} total</span>
              </div>
              @if (panel.bars.length === 0) {
                <p class="muted">No data yet.</p>
              } @else if (view() === 'chart') {
                <ul class="bars" [attr.aria-label]="panel.title">
                  @for (b of panel.bars; track b.key) {
                    <li [title]="b.label + ': ' + b.value + ' (' + share(b.value, panel.total) + '% of total)'">
                      <span>{{ b.label }}</span>
                      <span class="bar-track"><span class="bar-fill" [style.width.%]="b.pct"></span></span>
                      <span class="num">{{ b.value | number }}</span>
                    </li>
                  }
                </ul>
              } @else {
                <div class="table-wrap">
                  <table class="table">
                    <thead><tr><th>{{ panel.dimension }}</th><th class="num">Applications</th><th class="num">Share</th></tr></thead>
                    <tbody>
                      @for (b of panel.bars; track b.key) {
                        <tr><td>{{ b.label }}</td><td class="num">{{ b.value | number }}</td><td class="num">{{ share(b.value, panel.total) }}%</td></tr>
                      }
                    </tbody>
                  </table>
                </div>
              }
            </div>
          }
        </section>
      }
    </main>
  `,
})
export class DashboardPage implements OnInit {
  private readonly loans = inject(LoansApi);

  protected readonly data = signal<DashboardDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly view = signal<'chart' | 'table'>('chart');

  protected readonly inFlight = computed(() => {
    const s = this.data()?.byStatus ?? {};
    return ['Submitted', 'KycPending', 'KycManualReview', 'CreditCheckPending', 'UnderReview', 'Sanctioned', 'DisbursementPending']
      .reduce((sum, k) => sum + (s[k] ?? 0), 0);
  });

  protected readonly panels = computed(() => {
    const d = this.data();
    if (!d) return [];
    const sum = (r: Record<string, number>) => Object.values(r).reduce((a, b) => a + b, 0);
    return [
      { title: 'Applications by status', dimension: 'Status', total: sum(d.byStatus), bars: toBars(d.byStatus, STATUS_ORDER) },
      { title: 'Applications by product', dimension: 'Product', total: sum(d.byProduct), bars: toBars(d.byProduct) },
    ];
  });

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.error.set(null);
    this.loans.dashboard().subscribe({ next: (d) => this.data.set(d), error: (e: ApiError) => this.error.set(e) });
  }

  protected share(value: number, total: number): string {
    return total ? ((value / total) * 100).toFixed(1) : '0';
  }
}
