import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AuthService, ToastContainer } from '@nbfc/shared';

/** Standalone dev host for this remote. */
@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, ToastContainer],
  template: `
    @if (auth.user(); as user) {
      <header class="topbar">
        <div class="topbar-inner">
          <span class="brand"><span class="brand-mark">₹</span> mfe-applications <span class="badge badge-warn">standalone</span></span>
          <div class="user-menu">
            <span class="user-name">{{ user.fullName }}</span>
            <button type="button" class="btn btn-secondary btn-sm" (click)="auth.logout()">Sign out</button>
          </div>
        </div>
      </header>
    }
    <router-outlet />
    <nbfc-toasts />
  `,
})
export class App {
  protected readonly auth = inject(AuthService);
}
