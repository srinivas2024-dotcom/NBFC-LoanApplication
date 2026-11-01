import { DatePipe, LowerCasePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { filter, interval } from 'rxjs';
import {
  ApiError,
  AuthService,
  CreditApi,
  ErrorAlert,
  HumanizePipe,
  InrPipe,
  PagedResult,
  Paginator,
  ReviewStage,
  ReviewTaskDto,
  Spinner,
  StatusBadge,
  ToastService,
} from '@nbfc/shared';

const REFRESH_MS = 30_000;

/**
 * Officer review queue. Loan Officers see the OfficerReview stage, Credit Managers the CreditApproval stage
 * (the Credit service applies the same default). Users holding both roles can switch stage.
 */
@Component({
  selector: 'mfe-review-queue',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink, DatePipe, LowerCasePipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert, Paginator],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>Review queue</h1>
          <p class="muted">{{ stageHint() }}</p>
        </div>
        <button type="button" class="btn btn-secondary btn-sm" (click)="load()">Refresh</button>
      </header>

      <div class="filters">
        <label class="field">
          <span>Stage</span>
          <select [ngModel]="stage()" (ngModelChange)="setFilter(stage, $event)">
            <option value="OfficerReview">Officer review{{ canWork('OfficerReview') ? '' : ' (Loan Officers)' }}</option>
            <option value="CreditApproval">Credit approval{{ canWork('CreditApproval') ? '' : ' (Credit Managers)' }}</option>
          </select>
        </label>
        <label class="field">
          <span>Status</span>
          <select [ngModel]="status()" (ngModelChange)="setFilter(status, $event)">
            <option value="">Open &amp; claimed</option>
            <option value="Open">Open (unassigned)</option>
            <option value="Claimed">Claimed</option>
            <option value="Completed">Completed</option>
          </select>
        </label>
        <label class="check" style="margin: 0 0 .6rem">
          <input type="checkbox" [ngModel]="mine()" (ngModelChange)="setFilter(mine, $event)" />
          <span>Only my tasks</span>
        </label>
      </div>

      <nbfc-error [error]="error()" />

      @if (!canWork(stage())) {
        <div class="alert alert-info">
          Read-only: these tasks are worked by {{ stage() === 'OfficerReview' ? 'Loan Officers' : 'Credit Managers' }}.
          {{ stage() === 'OfficerReview' ? 'Once a Loan Officer verifies the documents and recommends a case, it moves to Credit approval.' : '' }}
        </div>
      }

      @if (!result() && !error()) {
        <nbfc-spinner />
      } @else if (result(); as r) {
        @if (r.items.length === 0) {
          <div class="card empty">
            <h3>Queue is clear</h3>
            <p>No tasks match these filters. New tasks appear automatically.</p>
            @if (elsewhere(); as n) {
              <p>
                {{ n }} {{ n === 1 ? 'application is' : 'applications are' }} still at {{ otherStage() | humanize | lowercase }}
                with {{ otherStage() === 'OfficerReview' ? 'Loan Officers' : 'Credit Managers' }}.
                {{ otherStage() === 'OfficerReview' ? 'They reach you after a Loan Officer verifies the documents and sends them to credit approval.' : '' }}
              </p>
              <button type="button" class="btn btn-secondary btn-sm" (click)="setFilter(stage, otherStage())">View them</button>
            }
          </div>
        } @else {
          <div class="table-wrap">
            <table class="table">
              <thead>
                <tr>
                  <th>Application</th>
                  <th>Product</th>
                  <th class="num">Amount</th>
                  <th>Grade</th>
                  <th>Assessment</th>
                  <th>Stage</th>
                  <th>Status</th>
                  <th>Due</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (t of r.items; track t.id) {
                  <tr [class.overdue]="t.isOverdue">
                    <td><a class="mono" [routerLink]="['tasks', t.id]">{{ t.applicationNumber }}</a></td>
                    <td>{{ t.productCode }}</td>
                    <td class="num">{{ t.requestedAmount | inr }}</td>
                    <td><strong>{{ t.riskGrade }}</strong></td>
                    <td><nbfc-status [value]="t.outcome" /></td>
                    <td>{{ t.stage | humanize }}</td>
                    <td>
                      <nbfc-status [value]="t.status" />
                      @if (t.assignedTo === myId()) { <span class="muted" style="font-size: .8rem"> · you</span> }
                    </td>
                    <td class="nowrap" [style.color]="t.isOverdue ? 'var(--danger)' : null">
                      {{ t.dueAt | date: 'dd MMM, h:mm a' }}
                      @if (t.isOverdue) { <div style="font-size: .75rem; font-weight: 600">OVERDUE</div> }
                    </td>
                    <td class="right nowrap">
                      @if (!canWork(t.stage)) {
                        <span class="muted" style="font-size: .8rem; margin-right: .5rem">With {{ t.stage === 'OfficerReview' ? 'Loan Officer' : 'Credit Manager' }}</span>
                        <a class="btn btn-secondary btn-sm" [routerLink]="['tasks', t.id]">View</a>
                      } @else if (t.status === 'Open') {
                        <button type="button" class="btn btn-primary btn-sm" [disabled]="claiming() === t.id" (click)="claim(t)">Claim</button>
                      } @else {
                        <a class="btn btn-secondary btn-sm" [routerLink]="['tasks', t.id]">Open</a>
                      }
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
export class ReviewQueuePage {
  private readonly credit = inject(CreditApi);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly pageSize = 20;
  protected readonly myId = computed(() => this.auth.user()?.id ?? null);

  protected readonly stage = signal<ReviewStage>(this.auth.hasAnyRole('LoanOfficer') ? 'OfficerReview' : 'CreditApproval');
  protected readonly status = signal('');
  protected readonly mine = signal(false);
  protected readonly page = signal(1);

  protected readonly result = signal<PagedResult<ReviewTaskDto> | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly claiming = signal<string | null>(null);
  /** Open/claimed tasks waiting at the other stage, shown when this one is empty so an empty queue is explained. */
  protected readonly elsewhere = signal(0);
  protected readonly otherStage = computed<ReviewStage>(() => (this.stage() === 'OfficerReview' ? 'CreditApproval' : 'OfficerReview'));

  protected readonly stageHint = computed(() =>
    this.stage() === 'OfficerReview'
      ? 'Verify the documents, assess each case and recommend it (or not) to a Credit Manager.'
      : 'Approve or reject cases recommended by Loan Officers, within your delegated authority.',
  );

  /** Mirrors the Credit service: Loan Officers work the officer stage, Credit Managers the approval stage. */
  protected canWork(stage: ReviewStage): boolean {
    return stage === 'OfficerReview' ? this.auth.hasAnyRole('LoanOfficer') : this.auth.hasAnyRole('CreditManager');
  }

  constructor() {
    // Reload whenever a filter or the page changes.
    effect(() => {
      this.stage();
      this.status();
      this.mine();
      this.page();
      untracked(() => this.load());
    });
    interval(REFRESH_MS)
      .pipe(filter(() => document.visibilityState === 'visible'), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load(true));
  }

  protected setFilter<T>(sig: { set(v: T): void }, value: T): void {
    sig.set(value);
    this.page.set(1);
  }

  load(silent = false): void {
    if (!silent) this.error.set(null);
    this.credit
      .queue({
        stage: this.stage(),
        status: this.status() || undefined,
        mine: this.mine() || undefined,
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (r) => {
          this.result.set(r);
          if (r.totalCount === 0) this.countElsewhere();
        },
        error: (e: ApiError) => {
          if (!silent) this.error.set(e);
        },
      });
  }

  private countElsewhere(): void {
    this.elsewhere.set(0);
    this.credit.queue({ stage: this.otherStage(), page: 1, pageSize: 1 }).subscribe({
      next: (r) => this.elsewhere.set(r.totalCount),
      error: () => this.elsewhere.set(0),
    });
  }

  claim(t: ReviewTaskDto): void {
    this.claiming.set(t.id);
    this.credit.claim(t.id).subscribe({
      next: () => {
        this.claiming.set(null);
        this.toasts.success(`${t.applicationNumber} claimed.`);
        void this.router.navigate(['/review/tasks', t.id]);
      },
      error: (e: ApiError) => {
        this.claiming.set(null);
        this.toasts.error(e.message);
        this.load();
      },
    });
  }
}
