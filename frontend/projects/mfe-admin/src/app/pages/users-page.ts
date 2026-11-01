import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormsModule, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { debounceTime, distinctUntilChanged, skip } from 'rxjs';
import {
  ApiError,
  applyServerErrors,
  AuthService,
  ErrorAlert,
  FieldError,
  HumanizePipe,
  PagedResult,
  Paginator,
  Patterns,
  Role,
  Spinner,
  STAFF_ROLES,
  StatusBadge,
  ToastService,
  UserDto,
  UsersApi,
} from '@nbfc/shared';

/** Admin: create staff, change staff roles, activate / deactivate any account. */
@Component({
  selector: 'mfe-users-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, ReactiveFormsModule, HumanizePipe, StatusBadge, Spinner, ErrorAlert, FieldError, Paginator],
  template: `
    <main class="page">
      <header class="page-header">
        <div>
          <h1>Users</h1>
          <p class="muted">Customers register themselves; staff accounts are created here.</p>
        </div>
        <button type="button" class="btn btn-primary" (click)="showCreate.set(!showCreate())">{{ showCreate() ? 'Close' : '+ New staff user' }}</button>
      </header>

      @if (showCreate()) {
        <section class="card" style="margin-bottom: 1rem">
          <h2>New staff user</h2>
          <nbfc-error [error]="createError()" />
          <form [formGroup]="createForm" (ngSubmit)="create()" novalidate>
            <div class="grid grid-3">
              <label class="field"><span>Full name</span><input formControlName="fullName" />
                <nbfc-field-error [errors]="createForm.controls.fullName.errors" [show]="createForm.controls.fullName.touched" label="Name" /></label>
              <label class="field"><span>Email</span><input type="email" formControlName="email" />
                <nbfc-field-error [errors]="createForm.controls.email.errors" [show]="createForm.controls.email.touched" label="Email" /></label>
              <label class="field"><span>Mobile</span><input formControlName="mobile" inputmode="numeric" maxlength="10" />
                <nbfc-field-error [errors]="createForm.controls.mobile.errors" [show]="createForm.controls.mobile.touched" label="Mobile" /></label>
              <label class="field"><span>Role</span>
                <select formControlName="role">@for (r of staffRoles; track r) { <option [value]="r">{{ r | humanize }}</option> }</select></label>
              <label class="field"><span>Temporary password</span><input type="password" formControlName="password" autocomplete="new-password" />
                <small class="hint">Min. 8 chars with upper, lower case and a digit. Share it securely.</small>
                <nbfc-field-error [errors]="createForm.controls.password.errors" [show]="createForm.controls.password.touched" label="Password" /></label>
            </div>
            <div class="actions"><button type="submit" class="btn btn-primary" [disabled]="busy()">Create user</button></div>
          </form>
        </section>
      }

      <div class="filters">
        <label class="field" style="flex: 1; min-width: 220px"><span>Search</span>
          <input type="search" [ngModel]="search()" (ngModelChange)="search.set($event)" placeholder="Name, email or mobile" /></label>
        <label class="field"><span>Role</span>
          <select [ngModel]="role()" (ngModelChange)="role.set($event); page.set(1)">
            <option value="">All roles</option>
            <option value="Customer">Customer</option>
            @for (r of staffRoles; track r) { <option [value]="r">{{ r | humanize }}</option> }
          </select></label>
      </div>

      <nbfc-error [error]="error()" />
      @if (!result() && !error()) {
        <nbfc-spinner />
      } @else if (result(); as r) {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Name</th><th>Email</th><th>Mobile</th><th>Type</th><th>Roles</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (u of r.items; track u.id) {
                <tr>
                  <td><strong>{{ u.fullName }}</strong>@if (u.id === me()) { <span class="muted"> (you)</span> }</td>
                  <td>{{ u.email }}</td>
                  <td class="mono">{{ u.mobile }}</td>
                  <td>{{ u.userType }}</td>
                  <td>
                    @if (editing() === u.id) {
                      <div class="row" style="gap: .5rem">
                        @for (role of staffRoles; track role) {
                          <label class="check" style="margin: 0"><input type="checkbox" [checked]="draftRoles().includes(role)" (change)="toggleRole(role)" />{{ role | humanize }}</label>
                        }
                      </div>
                    } @else {
                      {{ rolesLabel(u) }}
                    }
                  </td>
                  <td><nbfc-status [value]="u.isActive ? 'Active' : 'Inactive'" /></td>
                  <td class="right nowrap">
                    @if (editing() === u.id) {
                      <button type="button" class="btn btn-secondary btn-sm" (click)="editing.set(null)">Cancel</button>
                      <button type="button" class="btn btn-primary btn-sm" [disabled]="busy() || draftRoles().length === 0" (click)="saveRoles(u)">Save</button>
                    } @else {
                      @if (u.userType === 'Staff') {
                        <button type="button" class="btn btn-ghost btn-sm" (click)="startEdit(u)">Roles</button>
                      }
                      @if (u.id !== me()) {
                        <button type="button" class="btn btn-sm" [class]="u.isActive ? 'btn btn-ghost btn-sm' : 'btn btn-secondary btn-sm'" [disabled]="busy()" (click)="toggleActive(u)">
                          {{ u.isActive ? 'Deactivate' : 'Activate' }}
                        </button>
                      }
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="empty">No users match.</td></tr>
              }
            </tbody>
          </table>
        </div>
        <nbfc-paginator [page]="page()" [pageSize]="pageSize" [totalCount]="r.totalCount" (pageChange)="page.set($event)" />
      }
    </main>
  `,
})
export class UsersPage {
  private readonly users = inject(UsersApi);
  private readonly toasts = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  protected readonly me = computed(() => this.auth.user()?.id);

  protected readonly staffRoles = STAFF_ROLES;
  protected readonly pageSize = 20;
  protected readonly search = signal('');
  private readonly debouncedSearch = signal('');
  protected readonly role = signal('');
  protected readonly page = signal(1);
  private readonly reloadTick = signal(0);

  protected readonly result = signal<PagedResult<UserDto> | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly createError = signal<ApiError | null>(null);
  protected readonly busy = signal(false);
  protected readonly showCreate = signal(false);
  protected readonly editing = signal<string | null>(null);
  protected readonly draftRoles = signal<Role[]>([]);

  protected readonly createForm = this.fb.group({
    fullName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    email: ['', [Validators.required, Validators.email]],
    mobile: ['', [Validators.required, Validators.pattern(Patterns.indianMobile)]],
    role: ['LoanOfficer' as Role, Validators.required],
    password: ['', [Validators.required, Validators.minLength(8), Validators.pattern(/^(?=.*[a-z])(?=.*[A-Z])(?=.*\d).+$/)]],
  });

  constructor() {
    toObservable(this.search)
      .pipe(skip(1), debounceTime(350), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe((s) => {
        this.page.set(1);
        this.debouncedSearch.set(s.trim());
      });
    effect(() => {
      const q = { search: this.debouncedSearch(), role: this.role(), page: this.page(), pageSize: this.pageSize };
      this.reloadTick();
      untracked(() => this.users.list(q).subscribe({ next: (r) => this.result.set(r), error: (e: ApiError) => this.error.set(e) }));
    });
  }

  protected rolesLabel(u: UserDto): string {
    return u.roles.map((r) => (r === 'LoanOfficer' ? 'Loan Officer' : r === 'CreditManager' ? 'Credit Manager' : r)).join(', ');
  }

  create(): void {
    if (this.createForm.invalid) return this.createForm.markAllAsTouched();
    this.busy.set(true);
    this.createError.set(null);
    const v = this.createForm.getRawValue();
    this.users.createStaff({ ...v, email: v.email.trim(), fullName: v.fullName.trim() }).subscribe({
      next: (u) => {
        this.busy.set(false);
        this.toasts.success(`${u.fullName} created.`);
        this.createForm.reset();
        this.showCreate.set(false);
        this.reloadTick.update((n) => n + 1);
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        if (!applyServerErrors(this.createForm, e)) this.createError.set(e);
      },
    });
  }

  startEdit(u: UserDto): void {
    this.editing.set(u.id);
    this.draftRoles.set(u.roles.filter((r) => STAFF_ROLES.includes(r)));
  }

  toggleRole(role: Role): void {
    this.draftRoles.update((list) => (list.includes(role) ? list.filter((r) => r !== role) : [...list, role]));
  }

  saveRoles(u: UserDto): void {
    this.mutate(this.users.setRoles(u.id, this.draftRoles()), `Roles updated for ${u.fullName}.`);
  }

  toggleActive(u: UserDto): void {
    this.mutate(this.users.setActive(u.id, !u.isActive), `${u.fullName} ${u.isActive ? 'deactivated' : 'activated'}.`);
  }

  private mutate(action: ReturnType<UsersApi['setActive']>, success: string): void {
    this.busy.set(true);
    action.subscribe({
      next: () => {
        this.busy.set(false);
        this.editing.set(null);
        this.toasts.success(success);
        this.reloadTick.update((n) => n + 1);
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        this.toasts.error(e.message);
      },
    });
  }
}
