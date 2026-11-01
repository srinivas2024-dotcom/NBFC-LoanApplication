import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import {
  ApiError,
  applyServerErrors,
  ErrorAlert,
  FieldError,
  InrPipe,
  LoansApi,
  ProductDto,
  ProductType,
  RepaymentType,
  SaveProductRequest,
  Spinner,
  StatusBadge,
  ToastService,
} from '@nbfc/shared';

/** Admin: product rules are data — limits, rate band, fees, FOIR/LTV caps — editable without a release. */
@Component({
  selector: 'mfe-products-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ReactiveFormsModule, InrPipe, StatusBadge, Spinner, ErrorAlert, FieldError],
  template: `
    <main class="page">
      <header class="page-header">
        <div><h1>Loan products</h1><p class="muted">Changes apply to new applications immediately.</p></div>
        <button type="button" class="btn btn-primary" (click)="edit(null)">+ New product</button>
      </header>

      @if (editingCode() !== undefined) {
        <section class="card" style="margin-bottom: 1rem">
          <h2>{{ editingCode() ? 'Edit ' + editingCode() : 'New product' }}</h2>
          <nbfc-error [error]="formError()" />
          <form [formGroup]="form" (ngSubmit)="save()" novalidate>
            <div class="grid grid-4">
              <label class="field"><span>Code</span><input formControlName="code" maxlength="10" style="text-transform: uppercase" />
                <nbfc-field-error [errors]="form.controls.code.errors" [show]="form.controls.code.touched" label="Code" /></label>
              <label class="field" style="grid-column: span 2"><span>Name</span><input formControlName="name" maxlength="100" />
                <nbfc-field-error [errors]="form.controls.name.errors" [show]="form.controls.name.touched" label="Name" /></label>
              <label class="field"><span>Type</span>
                <select formControlName="productType">@for (t of productTypes; track t) { <option [value]="t">{{ t }}</option> }</select></label>
              <label class="field"><span>Min amount (₹)</span><input type="number" formControlName="minAmount" /></label>
              <label class="field"><span>Max amount (₹)</span><input type="number" formControlName="maxAmount" /></label>
              <label class="field"><span>Min tenure (months)</span><input type="number" formControlName="minTenureMonths" /></label>
              <label class="field"><span>Max tenure (months)</span><input type="number" formControlName="maxTenureMonths" /></label>
              <label class="field"><span>Min rate % p.a.</span><input type="number" step="0.05" formControlName="minRateAnnual" /></label>
              <label class="field"><span>Max rate % p.a.</span><input type="number" step="0.05" formControlName="maxRateAnnual" /></label>
              <label class="field"><span>Processing fee %</span><input type="number" step="0.05" formControlName="processingFeePct" /></label>
              <label class="field"><span>Min processing fee (₹)</span><input type="number" formControlName="processingFeeMin" /></label>
              <label class="field"><span>Max FOIR % <span class="muted">(unsecured)</span></span><input type="number" formControlName="maxFoirPct" /></label>
              <label class="field"><span>Max LTV % <span class="muted">(gold)</span></span><input type="number" formControlName="maxLtvPct" /></label>
            </div>
            <div class="row">
              <span>Repayment types:</span>
              @for (r of repaymentTypes; track r) {
                <label class="check" style="margin: 0"><input type="checkbox" [checked]="form.controls.repaymentTypes.value.includes(r)" (change)="toggleRepayment(r)" />{{ r === 'Emi' ? 'EMI' : r }}</label>
              }
              <label class="check" style="margin: 0 0 0 1rem"><input type="checkbox" formControlName="isActive" />Active</label>
            </div>
            @if (form.errors?.['range']; as msg) { <p class="field-error">{{ msg }}</p> }
            <div class="actions">
              <button type="button" class="btn btn-secondary" (click)="editingCode.set(undefined)">Cancel</button>
              <button type="submit" class="btn btn-primary" [disabled]="busy()">Save product</button>
            </div>
          </form>
        </section>
      }

      <nbfc-error [error]="error()" />
      @if (!products()) {
        <nbfc-spinner />
      } @else {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Code</th><th>Name</th><th>Type</th><th class="num">Amount</th><th class="num">Tenure</th><th class="num">Rate</th><th class="num">Fee</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (p of products(); track p.code) {
                <tr>
                  <td class="mono">{{ p.code }}</td>
                  <td>{{ p.name }}</td>
                  <td>{{ p.productType }}</td>
                  <td class="num">{{ p.minAmount | inr: 'compact' }} – {{ p.maxAmount | inr: 'compact' }}</td>
                  <td class="num">{{ p.minTenureMonths }}–{{ p.maxTenureMonths }} mo</td>
                  <td class="num">{{ p.minRateAnnual }}–{{ p.maxRateAnnual }}%</td>
                  <td class="num">{{ p.processingFeePct }}% (min {{ p.processingFeeMin | inr }})</td>
                  <td><nbfc-status [value]="p.isActive ? 'Active' : 'Inactive'" /></td>
                  <td class="right nowrap">
                    <button type="button" class="btn btn-ghost btn-sm" (click)="edit(p)">Edit</button>
                    <button type="button" class="btn btn-ghost btn-sm" [disabled]="busy()" (click)="toggleActive(p)">{{ p.isActive ? 'Deactivate' : 'Activate' }}</button>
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
export class ProductsPage implements OnInit {
  private readonly loans = inject(LoansApi);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly productTypes: ProductType[] = ['Personal', 'Business', 'Gold'];
  protected readonly repaymentTypes: RepaymentType[] = ['Emi', 'Bullet'];

  protected readonly products = signal<ProductDto[] | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly formError = signal<ApiError | null>(null);
  protected readonly busy = signal(false);
  /** undefined = form closed, null = creating, string = editing that code. */
  protected readonly editingCode = signal<string | null | undefined>(undefined);

  protected readonly form = this.fb.group(
    {
      code: ['', [Validators.required, Validators.maxLength(10)]],
      name: ['', [Validators.required, Validators.maxLength(100)]],
      productType: ['Personal' as ProductType],
      minAmount: [10000, [Validators.required, Validators.min(1)]],
      maxAmount: [500000, [Validators.required, Validators.min(1)]],
      minTenureMonths: [6, [Validators.required, Validators.min(1), Validators.max(360)]],
      maxTenureMonths: [60, [Validators.required, Validators.min(1), Validators.max(360)]],
      minRateAnnual: [12, [Validators.required, Validators.min(0.01), Validators.max(36)]],
      maxRateAnnual: [24, [Validators.required, Validators.min(0.01), Validators.max(36)]],
      processingFeePct: [2, [Validators.required, Validators.min(0), Validators.max(10)]],
      processingFeeMin: [1000, [Validators.required, Validators.min(0)]],
      maxFoirPct: this.fb.control<number | null>(50, [Validators.min(1), Validators.max(100)]),
      maxLtvPct: this.fb.control<number | null>(null, [Validators.min(1), Validators.max(75)]),
      repaymentTypes: [['Emi'] as RepaymentType[]],
      isActive: [true],
    },
    {
      validators: (g) => {
        const v = g.value;
        if (v.minAmount > v.maxAmount) return { range: 'Min amount must not exceed max amount.' };
        if (v.minTenureMonths > v.maxTenureMonths) return { range: 'Min tenure must not exceed max tenure.' };
        if (v.minRateAnnual > v.maxRateAnnual) return { range: 'Min rate must not exceed max rate.' };
        if (!v.repaymentTypes?.length) return { range: 'Choose at least one repayment type.' };
        return null;
      },
    },
  );

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loans.allProducts().subscribe({ next: (p) => this.products.set(p), error: (e: ApiError) => this.error.set(e) });
  }

  edit(p: ProductDto | null): void {
    this.formError.set(null);
    this.editingCode.set(p?.code ?? null);
    if (p) {
      this.form.reset(toRequest(p));
      this.form.controls.code.disable();
    } else {
      this.form.reset();
      this.form.controls.code.enable();
    }
  }

  toggleRepayment(r: RepaymentType): void {
    const c = this.form.controls.repaymentTypes;
    c.setValue(c.value.includes(r) ? c.value.filter((x) => x !== r) : [...c.value, r]);
  }

  save(): void {
    if (this.form.invalid) return this.form.markAllAsTouched();
    const v = this.form.getRawValue();
    const existing = this.editingCode() ?? undefined;
    this.busy.set(true);
    this.loans.saveProduct({ ...v, code: v.code.toUpperCase() }, existing).subscribe({
      next: () => {
        this.busy.set(false);
        this.toasts.success(`Product ${v.code.toUpperCase()} saved.`);
        this.editingCode.set(undefined);
        this.load();
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        if (!applyServerErrors(this.form, e)) this.formError.set(e);
      },
    });
  }

  toggleActive(p: ProductDto): void {
    this.busy.set(true);
    this.loans.saveProduct({ ...toRequest(p), isActive: !p.isActive }, p.code).subscribe({
      next: () => {
        this.busy.set(false);
        this.toasts.success(`${p.code} ${p.isActive ? 'deactivated' : 'activated'}.`);
        this.load();
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        this.toasts.error(e.message);
      },
    });
  }
}

function toRequest(p: ProductDto): SaveProductRequest {
  return {
    code: p.code, name: p.name, productType: p.productType, minAmount: p.minAmount, maxAmount: p.maxAmount,
    minTenureMonths: p.minTenureMonths, maxTenureMonths: p.maxTenureMonths, minRateAnnual: p.minRateAnnual,
    maxRateAnnual: p.maxRateAnnual, processingFeePct: p.processingFeePct, processingFeeMin: p.processingFeeMin,
    maxFoirPct: p.maxFoirPct, maxLtvPct: p.maxLtvPct, repaymentTypes: p.repaymentTypes, isActive: p.isActive,
  };
}
