import { DatePipe, DecimalPipe, LowerCasePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { catchError, debounceTime, forkJoin, of, startWith, switchMap } from 'rxjs';
import {
  ApiError,
  applyServerErrors,
  ApplicationDetailDto,
  ApplicationDocumentsDto,
  ApplicationDocumentsPanel,
  AuthService,
  CreditApi,
  ErrorAlert,
  ExposureDto,
  FieldError,
  HumanizePipe,
  InrPipe,
  LoansApi,
  ReviewTaskDetailDto,
  Spinner,
  StatusBadge,
  ToastService,
} from '@nbfc/shared';
import { AssessmentPanel } from '../components/assessment-panel';

@Component({
  selector: 'mfe-task-detail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule, RouterLink, DatePipe, DecimalPipe, LowerCasePipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert, FieldError,
    AssessmentPanel, ApplicationDocumentsPanel,
  ],
  template: `
    <main class="page">
      <div class="breadcrumb"><a routerLink="/review">Review queue</a> / {{ detail()?.task?.applicationNumber ?? '…' }}</div>
      <nbfc-error [error]="error()" />
      @if (!detail() && !error()) {
        <nbfc-spinner />
      }

      @if (detail(); as d) {
        <header class="page-header">
          <div>
            <h1 class="row">
              <span class="mono">{{ d.task.applicationNumber }}</span>
              <nbfc-status [value]="d.task.status" />
              @if (d.task.isOverdue) { <span class="badge badge-danger">Overdue</span> }
            </h1>
            <p class="muted">
              {{ d.task.stage | humanize }} · {{ d.task.productCode }} · {{ d.task.requestedAmount | inr }} ·
              due {{ d.task.dueAt | date: 'dd MMM yyyy, h:mm a' }}
            </p>
          </div>
          <a class="btn btn-secondary btn-sm" [routerLink]="['/review/applications', d.task.applicationId]">Full application</a>
        </header>

        <div class="split">
          <div class="stack">
            <nbfc-application-documents [applicationId]="d.task.applicationId" (changed)="docs.set($event)" />

            <mfe-assessment-panel [assessment]="d.assessment" />

            @if (app(); as a) {
              <section class="card">
                <h2>Applicant &amp; loan</h2>
                <dl class="kv">
                  <dt>Purpose</dt><dd>{{ a.purpose }}</dd>
                  <dt>Employment</dt><dd>{{ a.applicant.employmentType | humanize }} · {{ a.applicant.employerName ?? a.applicant.businessName }}</dd>
                  @if (a.applicant.businessVintageMonths !== null) {
                    <dt>Business vintage</dt><dd>{{ a.applicant.businessVintageMonths }} months</dd>
                  }
                  @if (a.applicant.gstin) { <dt>GSTIN</dt><dd class="mono">{{ a.applicant.gstin }}</dd> }
                  @if (a.applicant.annualTurnover !== null) { <dt>Annual turnover</dt><dd>{{ a.applicant.annualTurnover | inr }}</dd> }
                  <dt>Monthly income</dt><dd>{{ a.applicant.monthlyIncome | inr }}</dd>
                  <dt>Existing obligations</dt><dd>{{ a.applicant.monthlyObligations | inr }}</dd>
                  <dt>Residence</dt><dd>{{ a.applicant.residenceType | humanize }}, {{ a.applicant.yearsAtResidence }} yrs</dd>
                  <dt>Tenure / repayment</dt><dd>{{ a.summary.tenureMonths }} months, {{ a.summary.repaymentType | humanize }}</dd>
                  @if (a.gold?.valuationAmount) {
                    <dt>Gold valuation</dt><dd>{{ a.gold!.valuationAmount | inr }} · {{ a.gold!.totalNetWeightGrams | number: '1.0-3' }} g net · packet {{ a.gold!.packetNumber }}</dd>
                  }
                </dl>
              </section>
            }
          </div>

          <aside class="stack">
            <!-- ---------------------------------------------- action panel -->
            <section class="card">
              <h2>Action</h2>
              <nbfc-error [error]="actionError()" />

              @switch (mode()) {
                @case ('claim') {
                  <p>This task is unassigned. Claim it to work on it.</p>
                  <button type="button" class="btn btn-primary btn-block" [disabled]="busy()" (click)="claim()">Claim task</button>
                }
                @case ('others') {
                  <div class="alert alert-info" style="margin: 0">This task is claimed by another reviewer.</div>
                }
                @case ('done') {
                  <div class="alert alert-success" style="margin: 0">This task is {{ d.task.status | lowercase }}.</div>
                }
                @case ('wrong-role') {
                  <div class="alert alert-info" style="margin: 0">
                    @if (d.task.stage === 'OfficerReview') {
                      Waiting for a Loan Officer to verify the documents and recommend this case. It then moves to the
                      Credit approval queue, where a Credit Manager can approve or reject it.
                    } @else {
                      Waiting for a Credit Manager to approve or reject this case.
                    }
                  </div>
                }
                @case ('recommend') {
                  <form [formGroup]="recommendForm" (ngSubmit)="recommend()" novalidate>
                    <div class="segmented" role="radiogroup" style="margin-bottom: 1rem">
                      <label><input type="radio" formControlName="recommend" [value]="true" />Recommend</label>
                      <label><input type="radio" formControlName="recommend" [value]="false" />Do not recommend</label>
                    </div>
                    <label class="field">
                      <span>Remarks for the Credit Manager</span>
                      <textarea formControlName="remarks" maxlength="1000" rows="5" placeholder="Income verified against bank statements; stable employment…"></textarea>
                      <nbfc-field-error [errors]="recommendForm.controls.remarks.errors" [show]="recommendForm.controls.remarks.touched" label="Remarks" />
                    </label>
                    @if (recommendForm.controls.recommend.value && !docsVerified()) {
                      <div class="alert alert-warn">Verify all required documents ({{ docsProgress() }}) before recommending.</div>
                    }
                    <button type="submit" class="btn btn-primary btn-block"
                      [disabled]="busy() || (recommendForm.controls.recommend.value && !docsVerified())">Send to credit approval</button>
                  </form>
                }
                @case ('decide') {
                  @if (iRecommended()) {
                    <div class="alert alert-warn">Maker-checker: you recommended this case, so another Credit Manager must decide it.</div>
                  }
                  @if (recommendation(); as r) {
                    <div class="alert" [class]="r.decision === 'Recommend' ? 'alert alert-success' : 'alert alert-danger'">
                      <strong>{{ r.decision | humanize }}</strong> by {{ r.decidedByName }}: {{ r.remarks }}
                    </div>
                  }
                  <form [formGroup]="decisionForm" (ngSubmit)="decide()" novalidate>
                    <div class="segmented" role="radiogroup" style="margin-bottom: 1rem">
                      <label><input type="radio" formControlName="approve" [value]="true" />Approve</label>
                      <label><input type="radio" formControlName="approve" [value]="false" />Reject</label>
                    </div>
                    @if (decisionForm.controls.approve.value) {
                      <label class="field">
                        <span>Approved amount (₹)</span>
                        <input type="number" formControlName="amount" />
                        <small class="hint">Eligible {{ d.assessment.eligibleAmount | inr }}, requested {{ d.assessment.requestedAmount | inr }}</small>
                        <nbfc-field-error [errors]="decisionForm.controls.amount.errors" [show]="decisionForm.controls.amount.touched" label="Amount" />
                      </label>
                      <div class="grid grid-2">
                        <label class="field">
                          <span>Rate % p.a.</span>
                          <input type="number" formControlName="interestRate" step="0.05" />
                          <small class="hint">{{ d.assessment.minRate }}–{{ d.assessment.maxRate }}%</small>
                          <nbfc-field-error [errors]="decisionForm.controls.interestRate.errors" [show]="decisionForm.controls.interestRate.touched" label="Rate" />
                        </label>
                        <label class="field">
                          <span>Tenure (months)</span>
                          <input type="number" formControlName="tenureMonths" />
                          <small class="hint">max {{ d.assessment.tenureMonths }}</small>
                          <nbfc-field-error [errors]="decisionForm.controls.tenureMonths.errors" [show]="decisionForm.controls.tenureMonths.touched" label="Tenure" />
                        </label>
                      </div>
                      @if (emi(); as q) {
                        <p class="muted">EMI {{ q.emi | inr }} · total interest {{ q.totalInterest | inr }}</p>
                      }
                      <label class="field">
                        <span>Conditions <span class="muted">(optional)</span></span>
                        <textarea formControlName="conditions" maxlength="1000" rows="2" placeholder="e.g. NACH mandate before disbursal"></textarea>
                      </label>
                    }
                    <label class="field">
                      <span>Remarks</span>
                      <textarea formControlName="remarks" maxlength="1000" rows="4"></textarea>
                      <nbfc-field-error [errors]="decisionForm.controls.remarks.errors" [show]="decisionForm.controls.remarks.touched" label="Remarks" />
                    </label>
                    @if (decisionForm.controls.approve.value && !docsVerified()) {
                      <div class="alert alert-warn">A Loan Officer must verify all required documents ({{ docsProgress() }}) before approval.</div>
                    }
                    <button type="submit" class="btn btn-block" [class]="decisionForm.controls.approve.value ? 'btn btn-block btn-success' : 'btn btn-block btn-danger'"
                      [disabled]="busy() || iRecommended() || (decisionForm.controls.approve.value && !docsVerified())">
                      {{ decisionForm.controls.approve.value ? 'Approve & issue sanction' : 'Reject application' }}
                    </button>
                  </form>
                }
              }
            </section>

            @if (exposure(); as e) {
              <section class="card">
                <h3>Customer exposure</h3>
                <dl class="kv">
                  <dt>Limit</dt><dd>{{ e.exposureLimit | inr }}</dd>
                  <dt>Utilised</dt><dd>{{ e.utilisedAmount | inr }}</dd>
                  <dt>Reserved</dt><dd>{{ e.reservedAmount | inr }}</dd>
                  <dt>Available</dt><dd [style.color]="e.available < d.task.requestedAmount ? 'var(--danger)' : null">{{ e.available | inr }}</dd>
                </dl>
              </section>
            }

            <section class="card">
              <h3>Decision trail</h3>
              @if (d.decisions.length === 0) {
                <p class="muted" style="margin: 0">No decisions yet.</p>
              }
              <ol class="timeline">
                @for (x of d.decisions; track x.decidedAt) {
                  <li>
                    <nbfc-status [value]="x.decision" />
                    <div class="muted" style="font-size: .8rem">{{ x.decidedByName }} ({{ x.decidedByRole | humanize }}) · {{ x.decidedAt | date: 'dd MMM, h:mm a' }}</div>
                    @if (x.approvedAmount !== null) {
                      <div style="font-size: .85rem">{{ x.approvedAmount | inr }} @ {{ x.approvedRate }}% for {{ x.approvedTenureMonths }} mo</div>
                    }
                    <div style="font-size: .85rem">{{ x.remarks }}</div>
                  </li>
                }
              </ol>
            </section>
          </aside>
        </div>
      }
    </main>
  `,
})
export class TaskDetailPage {
  private readonly credit = inject(CreditApi);
  private readonly loans = inject(LoansApi);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly id = input.required<string>();

  protected readonly detail = signal<ReviewTaskDetailDto | null>(null);
  protected readonly app = signal<ApplicationDetailDto | null>(null);
  protected readonly exposure = signal<ExposureDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly actionError = signal<ApiError | null>(null);
  protected readonly busy = signal(false);
  protected readonly docs = signal<ApplicationDocumentsDto | null>(null);
  /** The Credit service enforces the same rule; this only keeps the buttons honest. */
  protected readonly docsVerified = computed(() => !!this.docs()?.allVerified);
  protected readonly docsProgress = computed(() => {
    const d = this.docs();
    return d ? `${d.verifiedCount} of ${d.requiredCount} verified` : 'loading';
  });

  protected readonly recommendForm = this.fb.group({
    recommend: [true],
    remarks: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(1000)]],
  });

  protected readonly decisionForm = this.fb.group({
    approve: [true],
    amount: this.fb.control<number | null>(null),
    interestRate: this.fb.control<number | null>(null),
    tenureMonths: this.fb.control<number | null>(null),
    conditions: ['', Validators.maxLength(1000)],
    remarks: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(1000)]],
  });

  protected readonly mode = computed(() => {
    const d = this.detail();
    if (!d) return null;
    const t = d.task;
    if (t.status === 'Completed' || t.status === 'Cancelled') return 'done';
    const canWork = t.stage === 'OfficerReview' ? this.auth.hasAnyRole('LoanOfficer') : this.auth.hasAnyRole('CreditManager');
    if (!canWork) return 'wrong-role';
    if (t.status === 'Open') return 'claim';
    if (t.assignedTo !== this.auth.user()?.id) return 'others';
    return t.stage === 'OfficerReview' ? 'recommend' : 'decide';
  });

  protected readonly recommendation = computed(() =>
    [...(this.detail()?.decisions ?? [])].reverse().find((d) => d.decision === 'Recommend' || d.decision === 'NotRecommend') ?? null,
  );
  protected readonly iRecommended = computed(() => this.recommendation()?.decidedBy === this.auth.user()?.id);

  protected readonly emi = toSignal(
    this.decisionForm.valueChanges.pipe(
      startWith(null),
      debounceTime(400),
      switchMap(() => {
        const { approve, amount, interestRate, tenureMonths } = this.decisionForm.getRawValue();
        return approve && amount && interestRate && tenureMonths && this.decisionForm.valid
          ? this.loans.quote(amount, interestRate, tenureMonths).pipe(catchError(() => of(null)))
          : of(null);
      }),
    ),
    { initialValue: null },
  );

  constructor() {
    effect(() => {
      this.id();
      untracked(() => this.load());
    });
    // Rejection needs only remarks: drop the term fields from validation.
    const c = this.decisionForm.controls;
    c.approve.valueChanges.pipe(takeUntilDestroyed()).subscribe((approve) => {
      for (const ctrl of [c.amount, c.interestRate, c.tenureMonths]) {
        if (approve) ctrl.enable();
        else ctrl.disable();
      }
    });
  }

  load(): void {
    this.error.set(null);
    this.credit.task(this.id()).subscribe({
      next: (d) => {
        this.detail.set(d);
        this.configureDecisionForm(d);
        forkJoin({
          app: this.loans.get(d.task.applicationId).pipe(catchError(() => of(null))),
          exposure: this.auth.hasAnyRole('CreditManager')
            ? this.credit.exposure(d.task.customerId).pipe(catchError(() => of(null)))
            : of(null),
        }).subscribe(({ app, exposure }) => {
          this.app.set(app);
          this.exposure.set(exposure);
        });
      },
      error: (e: ApiError) => this.error.set(e),
    });
  }

  claim(): void {
    this.act(this.credit.claim(this.id()), 'Task claimed.', () => this.load());
  }

  recommend(): void {
    if (this.recommendForm.invalid) return this.recommendForm.markAllAsTouched();
    const v = this.recommendForm.getRawValue();
    this.act(this.credit.recommend(this.id(), { ...v, remarks: v.remarks.trim() }), 'Recommendation sent to credit approval.', () =>
      void this.router.navigate(['/review']),
    );
  }

  decide(): void {
    const f = this.decisionForm;
    if (f.invalid) return f.markAllAsTouched();
    const v = f.getRawValue();
    const body = v.approve
      ? { approve: true, amount: v.amount, interestRate: v.interestRate, tenureMonths: v.tenureMonths, conditions: v.conditions.trim() || null, remarks: v.remarks.trim() }
      : { approve: false, amount: null, interestRate: null, tenureMonths: null, conditions: null, remarks: v.remarks.trim() };
    this.act(this.credit.decide(this.id(), body), v.approve ? 'Approved. The sanction letter is being issued.' : 'Application rejected.', () =>
      void this.router.navigate(['/review']),
    );
  }

  /** Approval terms are bounded by the assessment exactly as the Credit service validates them. */
  private configureDecisionForm(d: ReviewTaskDetailDto): void {
    const a = d.assessment;
    const c = this.decisionForm.controls;
    const ltvCap = a.goldValuation ? Math.floor(a.goldValuation * 0.75) : Infinity;
    const maxAmount = Math.min(a.requestedAmount, ltvCap);
    c.amount.setValidators([Validators.required, Validators.min(1), Validators.max(maxAmount)]);
    c.interestRate.setValidators([Validators.required, Validators.min(a.minRate), Validators.max(a.maxRate)]);
    c.tenureMonths.setValidators([Validators.required, Validators.min(1), Validators.max(a.tenureMonths)]);
    this.decisionForm.patchValue({
      amount: Math.min(a.eligibleAmount || a.requestedAmount, maxAmount),
      interestRate: a.recommendedRate,
      tenureMonths: a.tenureMonths,
    });
  }

  private act(action: ReturnType<CreditApi['claim']>, success: string, after: () => void): void {
    this.busy.set(true);
    this.actionError.set(null);
    action.subscribe({
      next: () => {
        this.busy.set(false);
        this.toasts.success(success);
        after();
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        const form = this.mode() === 'decide' ? this.decisionForm : this.recommendForm;
        if (!applyServerErrors(form, e)) this.actionError.set(e);
      },
    });
  }
}
