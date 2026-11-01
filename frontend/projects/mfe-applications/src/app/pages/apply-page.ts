import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, forkJoin, map, of, startWith, switchMap } from 'rxjs';
import {
  ApiError,
  applyServerErrors,
  CreateApplicationRequest,
  EmiQuote,
  EmploymentType,
  ErrorAlert,
  FieldError,
  HumanizePipe,
  InrPipe,
  LoansApi,
  Patterns,
  ProductDto,
  RepaymentType,
  ResidenceType,
  Spinner,
  ToastService,
} from '@nbfc/shared';
import { BankAccountForm, KycDetailsForm, PersonalDetailsForm } from '../components/customer-forms';
import { ReadinessService } from '../readiness';

type Step = 0 | 1 | 2 | 3 | 4;

@Component({
  selector: 'mfe-apply-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule, RouterLink, InrPipe, HumanizePipe, FieldError, ErrorAlert, Spinner, PersonalDetailsForm, KycDetailsForm, BankAccountForm,
  ],
  template: `
    <main class="page page-narrow">
      <div class="breadcrumb"><a routerLink="..">My applications</a> / New</div>
      <header class="page-header">
        <div>
          <h1>Apply for a loan</h1>
          <p class="muted">Your details are encrypted and used only to assess this application.</p>
        </div>
      </header>

      <nav class="stepper" aria-label="Application steps">
        @for (label of stepLabels; track $index) {
          <button type="button" [class.active]="step() === $index" [class.done]="step() > $index" [disabled]="$index > step()" (click)="goTo($any($index))">
            {{ $index + 1 }}. {{ label }}
          </button>
        }
      </nav>

      <nbfc-error [error]="error()" />

      @if (loadingProducts()) {
        <nbfc-spinner label="Loading products…" />
      } @else {
        <form [formGroup]="form" (ngSubmit)="submit(true)" novalidate>
          <!-- ------------------------------------------------ step 1: loan -->
          @if (step() === 0) {
            <section class="card stack" formGroupName="loan">
              <fieldset>
                <legend>Choose a product</legend>
                <div class="grid grid-3">
                  @for (p of products(); track p.code) {
                    <label class="card" style="cursor: pointer" [style.border-color]="loan.controls.productCode.value === p.code ? 'var(--primary)' : null">
                      <div class="row-between">
                        <strong>{{ p.name }}</strong>
                        <input type="radio" formControlName="productCode" [value]="p.code" />
                      </div>
                      <div class="muted">{{ p.minAmount | inr: 'compact' }} – {{ p.maxAmount | inr: 'compact' }}</div>
                      <div class="muted">{{ p.minRateAnnual }}% – {{ p.maxRateAnnual }}% p.a. · up to {{ p.maxTenureMonths }} months</div>
                      @if (p.isSecured) {
                        <span class="badge badge-warn" style="margin-top: .4rem">Secured</span>
                      }
                    </label>
                  }
                </div>
                <nbfc-field-error [errors]="loan.controls.productCode.errors" [show]="loan.controls.productCode.touched" label="Product" />
              </fieldset>

              @if (product(); as p) {
                @if (p.productType === 'Gold') {
                  <div class="alert alert-info">
                    Gold loans need your jewellery to be valued at the branch. The final amount is limited to
                    {{ p.maxLtvPct ?? 75 }}% of the valuation.
                  </div>
                }
                <div class="grid grid-2">
                  <label class="field">
                    <span>Loan amount (₹)</span>
                    <input type="number" formControlName="amount" [min]="p.minAmount" [max]="p.maxAmount" step="1000" />
                    <small class="hint">{{ p.minAmount | inr }} to {{ p.maxAmount | inr }}</small>
                    <nbfc-field-error [errors]="loan.controls.amount.errors" [show]="loan.controls.amount.touched" label="Amount" />
                  </label>
                  <label class="field">
                    <span>Tenure (months)</span>
                    <input type="number" formControlName="tenureMonths" [min]="p.minTenureMonths" [max]="p.maxTenureMonths" />
                    <small class="hint">{{ p.minTenureMonths }} to {{ p.maxTenureMonths }} months</small>
                    <nbfc-field-error [errors]="loan.controls.tenureMonths.errors" [show]="loan.controls.tenureMonths.touched" label="Tenure" />
                  </label>
                </div>
                @if (p.repaymentTypes.length > 1) {
                  <div class="field">
                    <span>Repayment</span>
                    <div class="segmented" role="radiogroup">
                      @for (r of p.repaymentTypes; track r) {
                        <label><input type="radio" formControlName="repaymentType" [value]="r" />{{ r === 'Emi' ? 'Monthly EMI' : 'Bullet (interest monthly, principal at end)' }}</label>
                      }
                    </div>
                  </div>
                }
                <label class="field">
                  <span>Purpose of the loan</span>
                  <textarea formControlName="purpose" maxlength="300" placeholder="e.g. Home renovation, working capital for stock purchase"></textarea>
                  <nbfc-field-error [errors]="loan.controls.purpose.errors" [show]="loan.controls.purpose.touched" label="Purpose" />
                </label>

                @if (quote(); as q) {
                  <div class="card" style="background: var(--surface-2)">
                    <div class="grid grid-3">
                      <div class="stat">
                        <span class="stat-label">Indicative EMI</span>
                        <span class="stat-value">{{ q.low.emi | inr }} – {{ q.high.emi | inr }}</span>
                        <span class="stat-sub">at {{ q.low.interestRate }}% – {{ q.high.interestRate }}% p.a.</span>
                      </div>
                      <div class="stat">
                        <span class="stat-label">Processing fee (approx.)</span>
                        <span class="stat-value">{{ fee() | inr }}</span>
                        <span class="stat-sub">+ 18% GST</span>
                      </div>
                      <div class="stat">
                        <span class="stat-label">Total interest (best rate)</span>
                        <span class="stat-value">{{ q.low.totalInterest | inr }}</span>
                        <span class="stat-sub">final rate depends on your credit profile</span>
                      </div>
                    </div>
                  </div>
                }
              }
            </section>
          }

          <!-- ------------------------------------------------ step 2: applicant -->
          @if (step() === 1) {
            <section class="card" formGroupName="applicant">
              <div class="field">
                <span>Employment type</span>
                <div class="segmented" role="radiogroup">
                  @for (e of employmentTypes(); track e) {
                    <label><input type="radio" formControlName="employmentType" [value]="e" />{{ e | humanize }}</label>
                  }
                </div>
              </div>

              @if (applicant.controls.employmentType.value === 'Salaried') {
                <label class="field">
                  <span>Employer name</span>
                  <input formControlName="employerName" maxlength="150" autocomplete="organization" />
                  <nbfc-field-error [errors]="applicant.controls.employerName.errors" [show]="applicant.controls.employerName.touched" label="Employer name" />
                </label>
              } @else {
                <div class="grid grid-2">
                  <label class="field">
                    <span>Business name</span>
                    <input formControlName="businessName" maxlength="150" />
                    <nbfc-field-error [errors]="applicant.controls.businessName.errors" [show]="applicant.controls.businessName.touched" label="Business name" />
                  </label>
                  <label class="field">
                    <span>Business vintage (months)</span>
                    <input type="number" formControlName="businessVintageMonths" min="0" max="1200" />
                    <nbfc-field-error [errors]="applicant.controls.businessVintageMonths.errors" [show]="applicant.controls.businessVintageMonths.touched" label="Vintage" />
                  </label>
                  <label class="field">
                    <span>GSTIN <span class="muted">(optional)</span></span>
                    <input formControlName="gstin" maxlength="15" style="text-transform: uppercase" />
                    <nbfc-field-error [errors]="applicant.controls.gstin.errors" [show]="applicant.controls.gstin.touched" label="GSTIN" />
                  </label>
                  <label class="field">
                    <span>Annual turnover (₹) <span class="muted">(optional)</span></span>
                    <input type="number" formControlName="annualTurnover" min="0" />
                    <nbfc-field-error [errors]="applicant.controls.annualTurnover.errors" [show]="applicant.controls.annualTurnover.touched" label="Turnover" />
                  </label>
                </div>
              }

              <div class="grid grid-2">
                <label class="field">
                  <span>Net monthly income (₹)</span>
                  <input type="number" formControlName="monthlyIncome" min="0" />
                  <nbfc-field-error [errors]="applicant.controls.monthlyIncome.errors" [show]="applicant.controls.monthlyIncome.touched" label="Monthly income" />
                </label>
                <label class="field">
                  <span>Existing EMIs per month (₹)</span>
                  <input type="number" formControlName="monthlyObligations" min="0" />
                  <small class="hint">Total of all current loan / card EMIs. Enter 0 if none.</small>
                  <nbfc-field-error [errors]="applicant.controls.monthlyObligations.errors" [show]="applicant.controls.monthlyObligations.touched" label="Obligations" />
                </label>
                <label class="field">
                  <span>Residence</span>
                  <select formControlName="residenceType">
                    @for (r of residenceTypes; track r) {
                      <option [value]="r">{{ r | humanize }}</option>
                    }
                  </select>
                </label>
                <label class="field">
                  <span>Years at current residence</span>
                  <input type="number" formControlName="yearsAtResidence" min="0" max="100" />
                  <nbfc-field-error [errors]="applicant.controls.yearsAtResidence.errors" [show]="applicant.controls.yearsAtResidence.touched" label="Years" />
                </label>
              </div>
              @if (foir() !== null) {
                <p class="muted">Existing EMIs are {{ foir() }}% of your income.</p>
              }
            </section>
          }

          <!-- ------------------------------------------------ step 3: identity & KYC -->
          @if (step() === 2) {
            @if (readiness.current(); as r) {
              @if (!r.customer) {
                <div class="alert alert-info">
                  We are still setting up your customer record. This usually takes a few seconds.
                  <button type="button" class="btn btn-ghost btn-sm" (click)="reloadReadiness()">Check again</button>
                </div>
              }
              <div class="stack">
                <mfe-personal-details-form [readiness]="r" (saved)="reloadReadiness()" />
                <mfe-kyc-details-form [readiness]="r" (saved)="reloadReadiness()" />
              </div>
              @if (stepBlocked(); as msg) {
                <div class="alert alert-warn" style="margin-top: 1rem">{{ msg }}</div>
              }
            } @else {
              <nbfc-spinner label="Checking your profile…" />
            }
          }

          <!-- ------------------------------------------------ step 4: bank account -->
          @if (step() === 3) {
            @if (readiness.current(); as r) {
              <mfe-bank-account-form [readiness]="r" (saved)="reloadReadiness()" />
              @if (stepBlocked(); as msg) {
                <div class="alert alert-warn" style="margin-top: 1rem">{{ msg }}</div>
              }
            } @else {
              <nbfc-spinner />
            }
          }

          <!-- ------------------------------------------------ step 5: review -->
          @if (step() === 4) {
            <section class="grid grid-2">
              <div class="card">
                <div class="card-title"><h3>Loan</h3><button type="button" class="btn btn-ghost btn-sm" (click)="goTo(0)">Edit</button></div>
                <dl class="kv">
                  <dt>Product</dt><dd>{{ product()?.name }}</dd>
                  <dt>Amount</dt><dd>{{ loan.controls.amount.value | inr }}</dd>
                  <dt>Tenure</dt><dd>{{ loan.controls.tenureMonths.value }} months</dd>
                  <dt>Repayment</dt><dd>{{ loan.controls.repaymentType.value | humanize }}</dd>
                  <dt>Purpose</dt><dd>{{ loan.controls.purpose.value }}</dd>
                </dl>
              </div>
              <div class="card">
                <div class="card-title"><h3>Applicant</h3><button type="button" class="btn btn-ghost btn-sm" (click)="goTo(1)">Edit</button></div>
                <dl class="kv">
                  <dt>Employment</dt><dd>{{ applicant.controls.employmentType.value | humanize }}</dd>
                  <dt>{{ applicant.controls.employmentType.value === 'Salaried' ? 'Employer' : 'Business' }}</dt>
                  <dd>{{ applicant.controls.employmentType.value === 'Salaried' ? applicant.controls.employerName.value : applicant.controls.businessName.value }}</dd>
                  <dt>Monthly income</dt><dd>{{ applicant.controls.monthlyIncome.value | inr }}</dd>
                  <dt>Existing EMIs</dt><dd>{{ applicant.controls.monthlyObligations.value | inr }}</dd>
                  <dt>Residence</dt><dd>{{ applicant.controls.residenceType.value | humanize }}, {{ applicant.controls.yearsAtResidence.value }} yrs</dd>
                </dl>
              </div>
            </section>

            <section class="card" style="margin-top: 1rem">
              <h3>Before you submit</h3>
              @if (readiness.current(); as r) {
                <ul class="checklist">
                  <li><span [class]="r.profileComplete ? 'ok' : 'todo'">{{ r.profileComplete ? '✓' : '!' }}</span> Personal details and address</li>
                  <li><span [class]="r.kycSubmitted ? 'ok' : 'todo'">{{ r.kycSubmitted ? '✓' : '!' }}</span> PAN and Aadhaar details with consent</li>
                  <li><span [class]="r.bankVerified ? 'ok' : 'todo'">{{ r.bankVerified ? '✓' : '!' }}</span> Verified bank account for disbursal</li>
                </ul>
                @if (!r.ready) {
                  <div class="alert alert-warn">
                    Go back and complete the items above to submit. You can save this application as a draft now and submit it later.
                  </div>
                }
                <h3>What happens next</h3>
                <ol class="checklist" style="margin-bottom: 1rem">
                  <li><span class="muted">1</span> KYC: PAN, Aadhaar, CKYC, name match and age are verified automatically (seconds).</li>
                  <li><span class="muted">2</span> Credit check: we fetch your credit bureau report and assess eligibility (seconds).</li>
                  <li><span class="muted">3</span> Underwriting: a loan officer and a credit manager review and decide.</li>
                  <li><span class="muted">4</span> Sanction: you review the Key Fact Statement and accept the offer.</li>
                  <li><span class="muted">5</span> Disbursement: the money is credited to your bank account and your EMI schedule is generated.</li>
                </ol>
              } @else {
                <nbfc-spinner label="Checking your profile…" />
              }
              <label class="check">
                <input type="checkbox" formControlName="declaration" />
                <span>
                  I confirm the information is true, and I authorise the lender to verify it and obtain my credit report
                  from credit information companies for this application.
                </span>
              </label>
              <nbfc-field-error [errors]="form.controls.declaration.errors" [show]="form.controls.declaration.touched" label="Declaration" />
            </section>
          }

          <div class="actions">
            @if (step() > 0) {
              <button type="button" class="btn btn-secondary" (click)="goTo($any(step() - 1))">Back</button>
            }
            <span class="spacer"></span>
            @if (step() < 4) {
              <button type="button" class="btn btn-primary" [disabled]="!!stepBlocked() && step() >= 2" (click)="next()">Continue</button>
            } @else {
              <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="submit(false)">Save as draft</button>
              <button type="submit" class="btn btn-primary" [disabled]="busy() || !readiness.current()?.ready">
                {{ busy() ? 'Submitting…' : 'Submit application' }}
              </button>
            }
          </div>
        </form>
      }
    </main>
  `,
})
export class ApplyPage implements OnInit {
  private readonly loans = inject(LoansApi);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly readiness = inject(ReadinessService);

  protected readonly stepLabels = ['Loan details', 'About you', 'Identity & KYC', 'Bank account', 'Review & submit'];
  /** Business loans are for self-employed / business applicants only (the Loans service enforces the same rule). */
  protected readonly employmentTypes = computed<EmploymentType[]>(() =>
    this.product()?.productType === 'Business' ? ['SelfEmployed', 'Business'] : ['Salaried', 'SelfEmployed', 'Business'],
  );
  protected readonly residenceTypes: ResidenceType[] = ['Owned', 'Rented', 'Family', 'CompanyProvided'];

  protected readonly step = signal<Step>(0);
  protected readonly products = signal<ProductDto[]>([]);
  protected readonly loadingProducts = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly form = this.fb.group({
    loan: this.fb.group({
      productCode: ['', Validators.required],
      amount: [0, Validators.required],
      tenureMonths: [12, Validators.required],
      repaymentType: ['Emi' as RepaymentType, Validators.required],
      purpose: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(300)]],
    }),
    applicant: this.fb.group({
      employmentType: ['Salaried' as EmploymentType, Validators.required],
      employerName: ['', Validators.maxLength(150)],
      businessName: ['', Validators.maxLength(150)],
      businessVintageMonths: this.fb.control<number | null>(null, [Validators.min(0), Validators.max(1200)]),
      gstin: ['', Validators.pattern(new RegExp(Patterns.gstin.source, 'i'))],
      annualTurnover: this.fb.control<number | null>(null, Validators.min(0)),
      monthlyIncome: this.fb.control<number | null>(null, [Validators.required, Validators.min(1), Validators.max(100_000_000)]),
      monthlyObligations: this.fb.control<number | null>(0, [Validators.required, Validators.min(0), Validators.max(100_000_000)]),
      residenceType: ['Rented' as ResidenceType, Validators.required],
      yearsAtResidence: this.fb.control<number | null>(null, [Validators.required, Validators.min(0), Validators.max(100)]),
    }),
    declaration: [false, Validators.requiredTrue],
  });
  protected readonly loan = this.form.controls.loan;
  protected readonly applicant = this.form.controls.applicant;

  private readonly productCode = toSignal(this.loan.controls.productCode.valueChanges, { initialValue: '' });
  protected readonly product = computed(() => this.products().find((p) => p.code === this.productCode()) ?? null);

  private readonly loanValue = toSignal(this.loan.valueChanges, { initialValue: this.loan.getRawValue() });
  private readonly applicantValue = toSignal(this.applicant.valueChanges, { initialValue: this.applicant.getRawValue() });

  protected readonly fee = computed(() => {
    const p = this.product();
    const amount = this.loanValue().amount ?? 0;
    return p ? Math.max((amount * p.processingFeePct) / 100, p.processingFeeMin) : 0;
  });

  protected readonly foir = computed(() => {
    const { monthlyIncome, monthlyObligations } = this.applicantValue();
    return monthlyIncome ? Math.round(((monthlyObligations ?? 0) / monthlyIncome) * 100) : null;
  });

  /** EMI range at the product's best and worst rate, re-quoted (debounced) whenever amount/tenure change. */
  protected readonly quote = toSignal(
    this.loan.valueChanges.pipe(
      startWith(this.loan.getRawValue()),
      debounceTime(400),
      map(() => ({ p: this.product(), amount: this.loan.controls.amount.value, tenure: this.loan.controls.tenureMonths.value })),
      distinctUntilChanged((a, b) => a.p?.code === b.p?.code && a.amount === b.amount && a.tenure === b.tenure),
      switchMap(({ p, amount, tenure }) =>
        !p || this.loan.controls.amount.invalid || this.loan.controls.tenureMonths.invalid
          ? of(null)
          : forkJoin({
              low: this.loans.quote(amount, p.minRateAnnual, tenure),
              high: this.loans.quote(amount, p.maxRateAnnual, tenure),
            }).pipe(catchError(() => of(null as { low: EmiQuote; high: EmiQuote } | null))),
      ),
    ),
    { initialValue: null },
  );

  ngOnInit(): void {
    this.loans.products().subscribe({
      next: (list) => {
        this.products.set(list.filter((p) => p.isActive));
        this.loadingProducts.set(false);
        if (list.length === 1) this.loan.controls.productCode.setValue(list[0].code);
      },
      error: (e: ApiError) => {
        this.error.set(e);
        this.loadingProducts.set(false);
      },
    });

    this.loan.controls.productCode.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.applyProductRules());
    this.applicant.controls.employmentType.valueChanges
      .pipe(startWith(this.applicant.controls.employmentType.value), takeUntilDestroyed(this.destroyRef))
      .subscribe((t) => this.applyEmploymentRules(t));

    this.readiness.load().subscribe();
  }

  /** Why the KYC / bank step cannot be left yet (the Loans service would refuse the submission). */
  protected readonly stepBlocked = computed(() => {
    const r = this.readiness.current();
    if (this.step() === 2) {
      if (!r) return 'Checking your profile…';
      if (!r.profileComplete) return 'Save your personal details and address to continue.';
      if (!r.kycSubmitted) return 'Submit your PAN and Aadhaar details with consent to continue.';
    }
    if (this.step() === 3) {
      if (!r) return 'Checking your bank accounts…';
      if (!r.bankVerified) return 'Add a bank account that passes verification to continue.';
    }
    return null;
  });

  goTo(step: Step): void {
    if (step <= this.step()) this.step.set(step);
  }

  reloadReadiness(): void {
    this.readiness.load().subscribe();
  }

  next(): void {
    if (this.step() < 2) {
      const group = this.step() === 0 ? this.loan : this.applicant;
      if (group.invalid) {
        group.markAllAsTouched();
        return;
      }
    } else if (this.stepBlocked()) {
      return;
    }
    this.step.update((s) => (s + 1) as Step);
    if (this.step() >= 2) this.reloadReadiness();
  }

  /** Creates the application (Draft) and, when `andSubmit`, submits it straight away. */
  submit(andSubmit: boolean): void {
    if (this.loan.invalid || this.applicant.invalid) {
      this.form.markAllAsTouched();
      this.step.set(this.loan.invalid ? 0 : 1);
      return;
    }
    if (andSubmit && this.form.controls.declaration.invalid) {
      this.form.controls.declaration.markAsTouched();
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    this.loans
      .create(this.toRequest())
      .pipe(
        switchMap((created) =>
          !andSubmit
            ? of({ id: created.summary.id, submitted: false, submitError: null as ApiError | null })
            : this.loans.submit(created.summary.id).pipe(
                map(() => ({ id: created.summary.id, submitted: true, submitError: null as ApiError | null })),
                catchError((e: ApiError) => of({ id: created.summary.id, submitted: false, submitError: e })),
              ),
        ),
      )
      .subscribe({
        next: ({ id, submitted, submitError }) => {
          if (submitted) this.toasts.success('Application submitted. We will keep you posted at every step.');
          else if (submitError) this.toasts.error(`Saved as draft, but could not submit: ${submitError.message}`);
          else this.toasts.success('Application saved as a draft.');
          void this.router.navigate(['/applications', id]);
        },
        error: (e: ApiError) => {
          this.busy.set(false);
          if (!applyServerErrors(this.form, e)) this.error.set(e);
          if (this.loan.invalid) this.step.set(0);
          else if (this.applicant.invalid) this.step.set(1);
        },
      });
  }

  private applyProductRules(): void {
    const p = this.product();
    if (!p) return;
    const { amount, tenureMonths, repaymentType } = this.loan.controls;
    amount.setValidators([Validators.required, Validators.min(p.minAmount), Validators.max(p.maxAmount)]);
    tenureMonths.setValidators([Validators.required, Validators.min(p.minTenureMonths), Validators.max(p.maxTenureMonths)]);
    if (!amount.value || amount.value < p.minAmount || amount.value > p.maxAmount) amount.setValue(p.minAmount);
    if (tenureMonths.value < p.minTenureMonths || tenureMonths.value > p.maxTenureMonths) tenureMonths.setValue(p.minTenureMonths);
    if (!p.repaymentTypes.includes(repaymentType.value)) repaymentType.setValue(p.repaymentTypes[0]);
    const employment = this.applicant.controls.employmentType;
    if (p.productType === 'Business' && employment.value === 'Salaried') employment.setValue('SelfEmployed');
    amount.updateValueAndValidity();
    tenureMonths.updateValueAndValidity();
  }

  private applyEmploymentRules(type: EmploymentType): void {
    const c = this.applicant.controls;
    const salaried = type === 'Salaried';
    c.employerName.setValidators(salaried ? [Validators.required, Validators.maxLength(150)] : Validators.maxLength(150));
    c.businessName.setValidators(salaried ? Validators.maxLength(150) : [Validators.required, Validators.maxLength(150)]);
    c.businessVintageMonths.setValidators(
      salaried ? [Validators.min(0), Validators.max(1200)] : [Validators.required, Validators.min(0), Validators.max(1200)],
    );
    for (const ctrl of [c.employerName, c.businessName, c.businessVintageMonths]) ctrl.updateValueAndValidity({ emitEvent: false });
  }

  private toRequest(): CreateApplicationRequest {
    const l = this.loan.getRawValue();
    const a = this.applicant.getRawValue();
    const salaried = a.employmentType === 'Salaried';
    return {
      productCode: l.productCode,
      amount: l.amount,
      tenureMonths: l.tenureMonths,
      repaymentType: l.repaymentType,
      purpose: l.purpose.trim(),
      applicant: {
        employmentType: a.employmentType,
        employerName: salaried ? a.employerName.trim() : null,
        businessName: salaried ? null : a.businessName.trim(),
        businessVintageMonths: salaried ? null : a.businessVintageMonths,
        gstin: salaried || !a.gstin ? null : a.gstin.toUpperCase(),
        monthlyIncome: a.monthlyIncome ?? 0,
        monthlyObligations: a.monthlyObligations ?? 0,
        annualTurnover: salaried ? null : a.annualTurnover,
        residenceType: a.residenceType,
        yearsAtResidence: a.yearsAtResidence ?? 0,
      },
    };
  }
}
