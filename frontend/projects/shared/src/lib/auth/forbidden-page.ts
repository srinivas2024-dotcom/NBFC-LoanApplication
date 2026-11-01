import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from './auth.service';

/** The shell (main portal) during development, for standalone remotes served on their own ports. */
export const SHELL_URL = `${location.protocol}//${location.hostname}:4200`;

/** Target of roleGuard. Shared so remotes running standalone have it too (otherwise a wrong role would redirect-loop). */
@Component({
  selector: 'nbfc-forbidden-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <main class="page page-narrow">
      <div class="card empty">
        @if (portalHome(); as portal) {
          <h1>Use the main portal</h1>
          <p>This is a stand-alone development app that only contains some of the pages. Your home page is in the main portal.</p>
          <div class="row" style="justify-content: center">
            <a class="btn btn-primary" [href]="portal">Open the main portal</a>
            <button type="button" class="btn btn-secondary" (click)="auth.logout()">Sign in as someone else</button>
          </div>
        } @else {
          <h1>Access denied</h1>
          <p>Your role does not have access to this page.</p>
          <div class="row" style="justify-content: center">
            <a class="btn btn-primary" [routerLink]="auth.homeUrl()">Go to my home page</a>
            <button type="button" class="btn btn-secondary" (click)="auth.logout()">Sign in as someone else</button>
          </div>
        }
      </div>
    </main>
  `,
})
export class ForbiddenPage {
  protected readonly auth = inject(AuthService);

  /** Set via route data by standalone remotes: the shell's origin, where every role's home page lives. */
  readonly portalUrl = input<string>();

  /** In a standalone remote the user's home may not exist here; link to it in the shell instead. */
  protected readonly portalHome = computed(() => {
    const portal = this.portalUrl();
    return portal ? portal.replace(/\/$/, '') + this.auth.homeUrl() : null;
  });
}
