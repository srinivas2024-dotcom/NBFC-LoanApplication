import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import {
  ApiError,
  applyServerErrors,
  CustomersApi,
  ErrorAlert,
  FieldError,
  Gender,
  HumanizePipe,
  OccupationType,
  Patterns,
  StatusBadge,
  ToastService,
} from '@nbfc/shared';
import { INDIAN_STATES } from '../application-status';
import { Readiness } from '../readiness';

// The three onboarding forms the Loans service needs before it accepts an application. Shared by the
// apply wizard (as steps) and the Profile & KYC page. Each emits `saved` so the host reloads readiness.

const maxDob = (): string => {
  const d = new Date();
  d.setFullYear(d.getFullYear() - 18);
  return d.toISOString().slice(0, 10);
};

/** Runs a save call with busy / error handling and a success toast. */
function run(
  busy: { set(v: boolean): void },
  error: { set(v: ApiError | null): void },
  toasts: ToastService,
  action: Observable<unknown>,
  success: string,
  form: Parameters<typeof applyServerErrors>[0] | null,
  done: () => void,
): void {
  busy.set(true);
  error.set(null);
  action.subscribe({
    next: () => {
      busy.set(false);
      toasts.success(success);
      done();
    },
    error: (e: ApiError) => {
      busy.set(false);
      if (!form || !applyServerErrors(form, e)) error.set(e);
    },
  });
}

@Component({
  selector: 'mfe-personal-details-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, HumanizePipe, FieldError, ErrorAlert, StatusBadge],
  template: `
    <section class="card">
      <div class="card-title">
        <h2>{{ heading() }}</h2>
        <nbfc-status [value]="readiness().profileComplete ? 'Completed' : 'Pending'" />
      </div>
      <p class="muted" style="margin-top: 0">Your name and date of birth must match your PAN card; they are checked during KYC.</p>
      <nbfc-error [error]="error()" />
      <form [formGroup]="form" (ngSubmit)="save()" novalidate>
        <div class="grid grid-3">
          <label class="field"><span>First name</span><input formControlName="firstName" autocomplete="given-name" />
            <nbfc-field-error [errors]="form.controls.firstName.errors" [show]="form.controls.firstName.touched" label="First name" /></label>
          <label class="field"><span>Middle name <span class="muted">(optional)</span></span><input formControlName="middleName" autocomplete="additional-name" /></label>
          <label class="field"><span>Last name</span><input formControlName="lastName" autocomplete="family-name" />
            <nbfc-field-error [errors]="form.controls.lastName.errors" [show]="form.controls.lastName.touched" label="Last name" /></label>
          <label class="field"><span>Date of birth</span><input type="date" formControlName="dateOfBirth" [max]="maxDob" />
            <nbfc-field-error [errors]="form.controls.dateOfBirth.errors" [show]="form.controls.dateOfBirth.touched" label="Date of birth" /></label>
          <label class="field"><span>Gender</span>
            <select formControlName="gender">
              @for (g of genders; track g) { <option [value]="g">{{ g }}</option> }
            </select></label>
          <label class="field"><span>Occupation</span>
            <select formControlName="occupationType">
              @for (o of occupations; track o) { <option [value]="o">{{ o | humanize }}</option> }
            </select></label>
        </div>
        <h3>Current address</h3>
        <label class="field"><span>Address line 1</span><input formControlName="line1" autocomplete="address-line1" />
          <nbfc-field-error [errors]="form.controls.line1.errors" [show]="form.controls.line1.touched" label="Address" /></label>
        <label class="field"><span>Address line 2 <span class="muted">(optional)</span></span><input formControlName="line2" autocomplete="address-line2" /></label>
        <div class="grid grid-2">
          <label class="field"><span>City</span><input formControlName="city" autocomplete="address-level2" />
            <nbfc-field-error [errors]="form.controls.city.errors" [show]="form.controls.city.touched" label="City" /></label>
          <label class="field"><span>District <span class="muted">(optional)</span></span><input formControlName="district" /></label>
          <label class="field"><span>State</span>
            <select formControlName="stateCode">
              <option value="" disabled>Select state</option>
              @for (s of states; track s.code) { <option [value]="s.code">{{ s.name }}</option> }
            </select>
            <nbfc-field-error [errors]="form.controls.stateCode.errors" [show]="form.controls.stateCode.touched" label="State" /></label>
          <label class="field"><span>PIN code</span><input formControlName="pincode" inputmode="numeric" maxlength="6" autocomplete="postal-code" />
            <nbfc-field-error [errors]="form.controls.pincode.errors" [show]="form.controls.pincode.touched" label="PIN code" /></label>
        </div>
        <div class="actions">
          <button type="submit" class="btn btn-primary" [disabled]="busy() || !readiness().customer">Save details</button>
        </div>
      </form>
    </section>
  `,
})
export class PersonalDetailsForm {
  private readonly customers = inject(CustomersApi);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly readiness = input.required<Readiness>();
  readonly heading = input('Personal details');
  readonly saved = output<void>();

  protected readonly states = INDIAN_STATES;
  protected readonly genders: Gender[] = ['Male', 'Female', 'Other'];
  protected readonly occupations: OccupationType[] = ['Salaried', 'SelfEmployed', 'Business'];
  protected readonly maxDob = maxDob();
  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  protected readonly form = this.fb.group({
    firstName: ['', [Validators.required, Validators.maxLength(50)]],
    middleName: ['', Validators.maxLength(50)],
    lastName: ['', [Validators.required, Validators.maxLength(50)]],
    dateOfBirth: ['', Validators.required],
    gender: ['Male' as Gender, Validators.required],
    occupationType: ['Salaried' as OccupationType, Validators.required],
    line1: ['', [Validators.required, Validators.maxLength(200)]],
    line2: ['', Validators.maxLength(200)],
    city: ['', [Validators.required, Validators.maxLength(100)]],
    district: ['', Validators.maxLength(100)],
    stateCode: ['', Validators.required],
    pincode: ['', [Validators.required, Validators.pattern(Patterns.pincode)]],
  });

  constructor() {
    // Prefill from the saved profile, but never overwrite what the user is typing.
    effect(() => {
      const c = this.readiness().customer;
      untracked(() => {
        if (!c || this.form.dirty) return;
        const addr = c.addresses.find((a) => a.type === 'Current') ?? c.addresses[0];
        this.form.patchValue({
          firstName: c.firstName,
          middleName: c.middleName ?? '',
          lastName: c.lastName,
          dateOfBirth: c.dateOfBirth ?? '',
          gender: c.gender ?? 'Male',
          occupationType: c.occupationType ?? 'Salaried',
          line1: addr?.line1 ?? '',
          line2: addr?.line2 ?? '',
          city: addr?.city ?? '',
          district: addr?.district ?? '',
          stateCode: addr?.stateCode ?? '',
          pincode: addr?.pincode ?? '',
        });
      });
    });
  }

  protected save(): void {
    if (this.form.invalid) return this.form.markAllAsTouched();
    const v = this.form.getRawValue();
    const body = { ...v, middleName: v.middleName || null, line2: v.line2 || null, district: v.district || null };
    run(this.busy, this.error, this.toasts, this.customers.updateProfile(body), 'Personal details saved.', this.form, () => {
      this.form.markAsPristine();
      this.saved.emit();
    });
  }
}

@Component({
  selector: 'mfe-kyc-details-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, DatePipe, FieldError, ErrorAlert, StatusBadge],
  template: `
    <section class="card">
      <div class="card-title">
        <h2>{{ heading() }}</h2>
        <nbfc-status [value]="readiness().customer?.kycStatus ?? 'NotStarted'" />
      </div>
      <nbfc-error [error]="error()" />
      @if (readiness().kycSubmitted) {
        <dl class="kv">
          <dt>PAN</dt><dd class="mono">{{ readiness().customer!.panMasked }}</dd>
          <dt>Aadhaar</dt><dd class="mono">{{ readiness().customer!.aadhaarMasked }}</dd>
          @if (readiness().customer!.kycVerifiedAt) {
            <dt>Verified on</dt><dd>{{ readiness().customer!.kycVerifiedAt | date: 'dd MMM yyyy' }}</dd>
            <dt>Valid until</dt><dd>{{ readiness().customer!.kycValidUntil | date: 'dd MMM yyyy' }}</dd>
          }
        </dl>
        @if (readiness().customer!.kycStatus !== 'Verified') {
          <p class="muted" style="margin: .75rem 0 0">
            Your PAN, Aadhaar and CKYC records are verified automatically when you submit a loan application.
          </p>
        }
      } @else {
        <p class="muted" style="margin-top: 0">
          Used to verify your identity (PAN with the Income Tax Department, Aadhaar offline e-KYC, CKYC registry) and to fetch
          your credit bureau report.
        </p>
        <form [formGroup]="form" (ngSubmit)="save()" novalidate>
          <div class="grid grid-2">
            <label class="field"><span>PAN</span><input formControlName="pan" maxlength="10" style="text-transform: uppercase" placeholder="ABCPE1234F" />
              <small class="hint">Individual PAN: 4th character is P.</small>
              <nbfc-field-error [errors]="form.controls.pan.errors" [show]="form.controls.pan.touched" label="PAN" /></label>
            <label class="field"><span>Aadhaar number</span><input formControlName="aadhaarNumber" inputmode="numeric" maxlength="12" autocomplete="off" />
              <small class="hint">Stored in a secure vault; we keep only the last 4 digits.</small>
              <nbfc-field-error [errors]="form.controls.aadhaarNumber.errors" [show]="form.controls.aadhaarNumber.touched" label="Aadhaar" /></label>
          </div>
          <label class="check"><input type="checkbox" formControlName="consentKyc" /><span>I consent to verification of my PAN, Aadhaar and CKYC records for KYC. <strong>(required)</strong></span></label>
          <label class="check"><input type="checkbox" formControlName="consentBureau" /><span>I authorise the lender to obtain my credit report from credit bureaus. <strong>(required)</strong></span></label>
          <label class="check"><input type="checkbox" formControlName="consentCommunication" /><span>Send me updates by SMS and email.</span></label>
          <nbfc-field-error [errors]="form.controls.consentKyc.errors ?? form.controls.consentBureau.errors" [show]="form.controls.consentKyc.touched" label="Consent" />
          <div class="actions">
            <button type="submit" class="btn btn-primary" [disabled]="busy() || !readiness().customer">Submit KYC details</button>
          </div>
        </form>
      }
    </section>
  `,
})
export class KycDetailsForm {
  private readonly customers = inject(CustomersApi);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly readiness = input.required<Readiness>();
  readonly heading = input('KYC (PAN & Aadhaar)');
  readonly saved = output<void>();

  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly form = this.fb.group({
    pan: ['', [Validators.required, Validators.pattern(new RegExp(Patterns.pan.source, 'i'))]],
    aadhaarNumber: ['', [Validators.required, Validators.pattern(Patterns.aadhaar)]],
    consentKyc: [false, Validators.requiredTrue],
    consentBureau: [false, Validators.requiredTrue],
    consentCommunication: [true],
  });

  protected save(): void {
    if (this.form.invalid) return this.form.markAllAsTouched();
    const v = this.form.getRawValue();
    run(this.busy, this.error, this.toasts, this.customers.submitKyc({ ...v, pan: v.pan.toUpperCase() }), 'KYC details submitted.', this.form, () =>
      this.saved.emit(),
    );
  }
}

@Component({
  selector: 'mfe-bank-account-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, FieldError, ErrorAlert, StatusBadge],
  template: `
    <section class="card">
      <div class="card-title">
        <h2>{{ heading() }}</h2>
        <nbfc-status [value]="readiness().bankVerified ? 'Verified' : 'Pending'" />
      </div>
      <nbfc-error [error]="error()" />
      @if (readiness().accounts.length) {
        <div class="table-wrap" style="margin-bottom: 1rem">
          <table class="table">
            <thead><tr><th>Bank</th><th>Account</th><th>IFSC</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (acc of readiness().accounts; track acc.id) {
                <tr>
                  <td>{{ acc.bankName }} <span class="muted">· {{ acc.accountType }}</span></td>
                  <td class="mono">{{ acc.accountNumberMasked }}</td>
                  <td class="mono">{{ acc.ifsc }}</td>
                  <td>
                    <nbfc-status [value]="acc.verificationStatus" />
                    @if (acc.failureReason) { <div class="muted" style="font-size: .8rem">{{ acc.failureReason }}</div> }
                  </td>
                  <td class="right">
                    @if (acc.isPrimary) {
                      <span class="badge badge-info">Primary</span>
                    } @else if (acc.verificationStatus === 'Verified') {
                      <button type="button" class="btn btn-ghost btn-sm" [disabled]="busy()" (click)="setPrimary(acc.id)">Make primary</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <p class="muted" style="margin-top: 0">
          The loan is paid into this account. We verify it instantly with a ₹1 deposit (penny drop) and match the account holder's name.
        </p>
      }

      @if (!showForm() && readiness().accounts.length) {
        <button type="button" class="btn btn-secondary" (click)="showForm.set(true)">+ Add another account</button>
      } @else {
        <form [formGroup]="form" (ngSubmit)="save()" novalidate>
          <div class="grid grid-2">
            <label class="field"><span>Account holder name</span><input formControlName="accountHolderName" autocomplete="name" />
              <nbfc-field-error [errors]="form.controls.accountHolderName.errors" [show]="form.controls.accountHolderName.touched" label="Name" /></label>
            <label class="field"><span>Bank name</span><input formControlName="bankName" />
              <nbfc-field-error [errors]="form.controls.bankName.errors" [show]="form.controls.bankName.touched" label="Bank name" /></label>
            <label class="field"><span>Account number</span><input formControlName="accountNumber" inputmode="numeric" maxlength="18" autocomplete="off" />
              <nbfc-field-error [errors]="form.controls.accountNumber.errors" [show]="form.controls.accountNumber.touched" label="Account number" /></label>
            <label class="field"><span>IFSC</span><input formControlName="ifsc" maxlength="11" style="text-transform: uppercase" placeholder="HDFC0001234" />
              <nbfc-field-error [errors]="form.controls.ifsc.errors" [show]="form.controls.ifsc.touched" label="IFSC" /></label>
            <label class="field"><span>Account type</span>
              <select formControlName="accountType"><option value="Savings">Savings</option><option value="Current">Current</option></select></label>
          </div>
          <div class="actions">
            @if (readiness().accounts.length) {
              <button type="button" class="btn btn-secondary" (click)="showForm.set(false)">Cancel</button>
            }
            <button type="submit" class="btn btn-primary" [disabled]="busy() || !readiness().customer">
              {{ busy() ? 'Verifying…' : 'Add & verify account' }}
            </button>
          </div>
        </form>
      }
    </section>
  `,
})
export class BankAccountForm {
  private readonly customers = inject(CustomersApi);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly readiness = input.required<Readiness>();
  readonly heading = input('Bank account for disbursal');
  readonly saved = output<void>();

  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly showForm = signal(false);
  protected readonly form = this.fb.group({
    accountHolderName: ['', [Validators.required, Validators.maxLength(100)]],
    bankName: ['', [Validators.required, Validators.maxLength(100)]],
    accountNumber: ['', [Validators.required, Validators.pattern(Patterns.accountNumber)]],
    ifsc: ['', [Validators.required, Validators.pattern(new RegExp(Patterns.ifsc.source, 'i'))]],
    accountType: ['Savings' as 'Savings' | 'Current'],
  });

  constructor() {
    effect(() => {
      const name = this.readiness().customer?.fullName;
      untracked(() => {
        if (name && !this.form.controls.accountHolderName.value) this.form.controls.accountHolderName.setValue(name);
      });
    });
  }

  protected save(): void {
    if (this.form.invalid) return this.form.markAllAsTouched();
    const v = this.form.getRawValue();
    run(this.busy, this.error, this.toasts, this.customers.addBankAccount({ ...v, ifsc: v.ifsc.toUpperCase() }), 'Bank account added.', this.form, () => {
      this.form.reset({ accountHolderName: this.readiness().customer?.fullName ?? '', accountType: 'Savings' });
      this.showForm.set(false);
      this.saved.emit();
    });
  }

  protected setPrimary(id: string): void {
    run(this.busy, this.error, this.toasts, this.customers.setPrimary(id), 'Primary account updated.', null, () => this.saved.emit());
  }
}
