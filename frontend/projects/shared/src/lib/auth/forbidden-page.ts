import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from './auth.service';

/** Target of roleGuard. Shared so remotes running standalone have it too (otherwise a wrong role would redirect-loop). */
@Component({
  selector: 'nbfc-forbidden-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <main class="page page-narrow">
      <div class="card empty">
        <h1>Access denied</h1>
        <p>Your role does not have access to this page.</p>
        <div class="row" style="justify-content: center">
          <a class="btn btn-primary" [routerLink]="auth.homeUrl()">Go to my home page</a>
          <button type="button" class="btn btn-secondary" (click)="auth.logout()">Sign in as someone else</button>
        </div>
      </div>
    </main>
  `,
})
export class ForbiddenPage {
  protected readonly auth = inject(AuthService);
}
