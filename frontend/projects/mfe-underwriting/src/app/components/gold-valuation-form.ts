import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, applyServerErrors, ApplicationDetailDto, ErrorAlert, FieldError, GoldItemType, InrPipe, LoansApi, ToastService } from '@nbfc/shared';

const ITEM_TYPES: GoldItemType[] = ['Chain', 'Ring', 'Bangle', 'Necklace', 'Earring', 'Coin', 'Other'];

/** Branch gold appraisal (Loan Officer). Values are indicative: value = net g × rate(22K) × purity/22. */
@Component({
  selector: 'mfe-gold-valuation-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, InrPipe, ErrorAlert, FieldError],
  template: `
    <section class="card">
      <h2>Gold valuation</h2>
      <p class="muted">Record each item after testing purity. Net weight excludes stones and alloys.</p>
      <nbfc-error [error]="error()" />
      <form [formGroup]="form" (ngSubmit)="save()" novalidate>
        <div class="table-wrap" style="margin-bottom: 1rem">
          <table class="table" formArrayName="items">
            <thead><tr><th>Item</th><th>Qty</th><th>Gross g</th><th>Net g</th><th>Karat</th><th class="num">Est. value</th><th></th></tr></thead>
            <tbody>
              @for (row of form.controls.items.controls; track row; let i = $index) {
                <tr [formGroupName]="i">
                  <td><select formControlName="itemType">@for (t of itemTypes; track t) { <option [value]="t">{{ t }}</option> }</select></td>
                  <td><input type="number" formControlName="quantity" min="1" max="100" style="width: 4.5rem" /></td>
                  <td><input type="number" formControlName="grossWeightGrams" step="0.001" min="0.001" style="width: 6rem" /></td>
                  <td><input type="number" formControlName="netWeightGrams" step="0.001" min="0.001" style="width: 6rem" /></td>
                  <td><input type="number" formControlName="purityKarat" min="18" max="24" style="width: 4.5rem" /></td>
                  <td class="num">{{ itemValue(i) | inr }}</td>
                  <td><button type="button" class="btn-icon" [disabled]="form.controls.items.length === 1" (click)="removeItem(i)" aria-label="Remove item">✕</button></td>
                </tr>
                @if (row.touched && row.invalid) {
                  <tr><td colspan="7"><small class="field-error">{{ rowError(i) }}</small></td></tr>
                }
              }
            </tbody>
          </table>
        </div>
        <button type="button" class="btn btn-ghost btn-sm" (click)="addItem()">+ Add item</button>

        <div class="grid grid-3" style="margin-top: 1rem">
          <label class="field"><span>Rate per gram, 22K (₹)</span><input type="number" formControlName="ratePerGram22K" min="1" />
            <nbfc-field-error [errors]="form.controls.ratePerGram22K.errors" [show]="form.controls.ratePerGram22K.touched" label="Rate" /></label>
          <label class="field"><span>Branch code</span><input formControlName="branchCode" maxlength="10" style="text-transform: uppercase" />
            <nbfc-field-error [errors]="form.controls.branchCode.errors" [show]="form.controls.branchCode.touched" label="Branch code" /></label>
          <div class="stat"><span class="stat-label">Total valuation</span><span class="stat-value">{{ total() | inr }}</span>
            <span class="stat-sub">max loan at 75% LTV: {{ total() * 0.75 | inr }}</span></div>
        </div>
        <div class="actions">
          <button type="submit" class="btn btn-primary" [disabled]="busy()">Record valuation</button>
        </div>
      </form>
    </section>
  `,
})
export class GoldValuationForm {
  private readonly loans = inject(LoansApi);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly applicationId = input.required<string>();
  readonly saved = output<ApplicationDetailDto>();

  protected readonly itemTypes = ITEM_TYPES;
  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  protected readonly form = this.fb.group({
    items: this.fb.array([this.newItem()]),
    ratePerGram22K: [0, [Validators.required, Validators.min(1), Validators.max(100000)]],
    branchCode: ['', [Validators.required, Validators.maxLength(10)]],
  });

  private readonly value = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });

  protected readonly total = computed(() => {
    const v = this.value();
    return (v.items ?? []).reduce((sum, it) => sum + valueOf(it.netWeightGrams, it.purityKarat, v.ratePerGram22K), 0);
  });

  protected itemValue(i: number): number {
    const v = this.value();
    const it = v.items?.[i];
    return it ? valueOf(it.netWeightGrams, it.purityKarat, v.ratePerGram22K) : 0;
  }

  protected rowError(i: number): string {
    const row = this.form.controls.items.at(i);
    if (row.errors?.['netExceedsGross']) return 'Net weight cannot exceed gross weight.';
    return 'Check quantity (1–100), weights (> 0) and purity (18–24K).';
  }

  addItem(): void {
    this.form.controls.items.push(this.newItem());
  }

  removeItem(i: number): void {
    this.form.controls.items.removeAt(i);
  }

  save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const v = this.form.getRawValue();
    this.busy.set(true);
    this.error.set(null);
    this.loans.recordGoldValuation(this.applicationId(), { ...v, branchCode: v.branchCode.toUpperCase() }).subscribe({
      next: (detail) => {
        this.busy.set(false);
        this.toasts.success('Gold valuation recorded.');
        this.saved.emit(detail);
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        if (!applyServerErrors(this.form, e)) this.error.set(e);
      },
    });
  }

  private newItem() {
    return this.fb.group(
      {
        itemType: ['Chain' as GoldItemType, Validators.required],
        quantity: [1, [Validators.required, Validators.min(1), Validators.max(100)]],
        grossWeightGrams: [0, [Validators.required, Validators.min(0.001), Validators.max(10000)]],
        netWeightGrams: [0, [Validators.required, Validators.min(0.001), Validators.max(10000)]],
        purityKarat: [22, [Validators.required, Validators.min(18), Validators.max(24)]],
      },
      {
        validators: (g) => (g.value.netWeightGrams > g.value.grossWeightGrams ? { netExceedsGross: true } : null),
      },
    );
  }
}

function valueOf(net: number | undefined, karat: number | undefined, rate22k: number | undefined): number {
  return net && karat && rate22k ? (net * rate22k * karat) / 22 : 0;
}
