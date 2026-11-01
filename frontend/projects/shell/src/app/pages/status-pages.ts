import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-not-found-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <main class="page page-narrow">
      <div class="card empty">
        <h1>Page not found</h1>
        <p>The page you are looking for does not exist or has moved.</p>
        <a class="btn btn-primary" routerLink="/">Go home</a>
      </div>
    </main>
  `,
})
export class NotFoundPage {}

@Component({
  selector: 'app-remote-unavailable-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main class="page page-narrow">
      <div class="card empty">
        <h1>This section is temporarily unavailable</h1>
        <p>We could not load <span class="mono">{{ remoteName() }}</span>. Please try again in a moment.</p>
        <button type="button" class="btn btn-primary" (click)="reload()">Retry</button>
      </div>
    </main>
  `,
})
export class RemoteUnavailablePage {
  readonly remoteName = input<string>('');

  reload(): void {
    location.reload();
  }
}
