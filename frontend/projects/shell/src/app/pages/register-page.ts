import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiError, applyServerErrors, AuthService, ErrorAlert, FieldError, matchValidator, Patterns } from '@nbfc/shared';

/** Customer self-registration. Staff accounts are created by an Admin. */
@Component({
  selector: 'app-register-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, RouterLink, ErrorAlert, FieldError],
  template: `
    <main class="auth-page">
      <section class="card auth-card auth-card-wide">
        <div class="brand brand-lg"><span class="brand-mark">₹</span> NBFC Lending</div>
        <h1>Create your account</h1>
        <p class="muted">Apply for personal, business and gold loans online.</p>
        <nbfc-error [error]="error()" />

        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <label class="field">
            <span>Full name (as on PAN)</span>
            <input formControlName="fullName" autocomplete="name" />
            <nbfc-field-error [errors]="form.controls.fullName.errors" [show]="form.controls.fullName.touched" label="Full name" />
          </label>
          <div class="grid grid-2">
            <label class="field">
              <span>Email</span>
              <input type="email" formControlName="email" autocomplete="email" />
              <nbfc-field-error [errors]="form.controls.email.errors" [show]="form.controls.email.touched" label="Email" />
            </label>
            <label class="field">
              <span>Mobile</span>
              <input formControlName="mobile" inputmode="numeric" maxlength="10" autocomplete="tel-national" placeholder="9876543210" />
              <nbfc-field-error [errors]="form.controls.mobile.errors" [show]="form.controls.mobile.touched" label="Mobile number" />
            </label>
          </div>
          <div class="grid grid-2">
            <label class="field">
              <span>Password</span>
              <input type="password" formControlName="password" autocomplete="new-password" />
              <small class="hint">At least 8 characters, with upper- and lower-case letters and a digit.</small>
              <nbfc-field-error [errors]="form.controls.password.errors" [show]="form.controls.password.touched" label="Password" />
            </label>
            <label class="field">
              <span>Confirm password</span>
              <input type="password" formControlName="confirmPassword" autocomplete="new-password" />
              <nbfc-field-error [errors]="form.controls.confirmPassword.errors" [show]="form.controls.confirmPassword.touched" label="Confirmation" />
            </label>
          </div>
          <button class="btn btn-primary btn-block" type="submit" [disabled]="busy()">
            {{ busy() ? 'Creating account…' : 'Create account' }}
          </button>
        </form>
        <p class="muted center">Already registered? <a routerLink="/login">Sign in</a></p>
      </section>
    </main>
  `,
})
export class RegisterPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      fullName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
      email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
      mobile: ['', [Validators.required, Validators.pattern(Patterns.indianMobile)]],
      password: [
        '',
        [Validators.required, Validators.minLength(8), Validators.maxLength(100), Validators.pattern(/^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).+$/)],
      ],
      confirmPassword: ['', Validators.required],
    },
    { validators: matchValidator('password', 'confirmPassword') },
  );

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    const { confirmPassword: _, ...v } = this.form.getRawValue();
    this.auth.register({ ...v, fullName: v.fullName.trim(), email: v.email.trim() }).subscribe({
      next: () => void this.router.navigate(['/login'], { queryParams: { registered: 1 } }),
      error: (e: ApiError) => {
        if (!applyServerErrors(this.form, e)) this.error.set(e);
        this.busy.set(false);
      },
    });
  }
}
