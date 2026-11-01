import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiError } from '../http/api-error';
import { ErrorAlert, FieldError } from '../ui/widgets';
import { AuthService } from './auth.service';
import { canOpen } from './guards';

/** Sign-in for customers and staff. Lives in the shared lib so remotes can also run standalone. */
@Component({
  selector: 'nbfc-login-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, RouterLink, ErrorAlert, FieldError],
  template: `
    <main class="auth-page">
      <section class="card auth-card">
        <div class="brand brand-lg"><span class="brand-mark">₹</span> NBFC Lending</div>
        <h1>Sign in</h1>

        @if (expired()) {
          <div class="alert alert-info">Your session expired. Please sign in again.</div>
        }
        @if (registered()) {
          <div class="alert alert-success">Account created. Sign in to start your application.</div>
        }
        <nbfc-error [error]="error()" />

        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <label class="field">
            <span>Email</span>
            <input type="email" formControlName="email" autocomplete="username" autofocus />
            <nbfc-field-error [errors]="form.controls.email.errors" [show]="form.controls.email.touched" label="Email" />
          </label>
          <label class="field">
            <span>Password</span>
            <input type="password" formControlName="password" autocomplete="current-password" />
            <nbfc-field-error [errors]="form.controls.password.errors" [show]="form.controls.password.touched" label="Password" />
          </label>
          <button class="btn btn-primary btn-block" type="submit" [disabled]="busy()">
            {{ busy() ? 'Signing in…' : 'Sign in' }}
          </button>
        </form>

        @if (allowRegister() !== false) {
          <p class="muted center">New customer? <a routerLink="/register">Create an account</a></p>
        }
      </section>
    </main>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  readonly returnUrl = input<string>();
  readonly expired = input<string>();
  readonly registered = input<string>();
  /**
   * Set to false via route data (standalone remotes have no /register page). Router input binding sets inputs
   * missing from the route to undefined, which overrides any default here, so only an explicit false hides the link.
   */
  readonly allowRegister = input<boolean | undefined>(true);

  protected readonly busy = signal(false);
  protected readonly error = signal<ApiError | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    const { email, password } = this.form.getRawValue();
    this.auth.login(email.trim(), password).subscribe({
      next: () => {
        // Follow the return URL only if it is same-app (no open redirect) and this user's role can open it: the page
        // may have been left behind by someone else who signed out (a customer's /applications for an officer).
        const back = this.returnUrl();
        const sameApp = !!back && back.startsWith('/') && !back.startsWith('//');
        const target = sameApp && canOpen(this.auth, back) ? back : this.auth.homeUrl();
        void this.router.navigateByUrl(target);
      },
      error: (e: ApiError) => {
        this.error.set(e);
        this.busy.set(false);
      },
    });
  }
}
