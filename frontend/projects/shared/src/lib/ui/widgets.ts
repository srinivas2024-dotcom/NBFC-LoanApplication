import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { ApiError } from '../http/api-error';
import { humanize } from './formatting';

type Tone = 'neutral' | 'info' | 'warn' | 'success' | 'danger';

const TONES: Record<string, Tone> = {
  Draft: 'neutral',
  Submitted: 'info',
  KycPending: 'info',
  KycManualReview: 'warn',
  CreditCheckPending: 'info',
  UnderReview: 'warn',
  Sanctioned: 'success',
  DisbursementPending: 'info',
  Disbursed: 'success',
  Rejected: 'danger',
  Cancelled: 'neutral',
  Open: 'info',
  Claimed: 'warn',
  Completed: 'success',
  Eligible: 'success',
  Refer: 'warn',
  Ineligible: 'danger',
  Pass: 'success',
  Fail: 'danger',
  Verified: 'success',
  Pending: 'warn',
  Failed: 'danger',
  Issued: 'warn',
  Accepted: 'success',
  Declined: 'danger',
  Expired: 'neutral',
  Revoked: 'danger',
  Approve: 'success',
  Recommend: 'success',
  Reject: 'danger',
  NotRecommend: 'danger',
  Active: 'success',
  Inactive: 'neutral',
  ManualReview: 'warn',
  Uploaded: 'info',
  Passed: 'success',
  Inconclusive: 'warn',
  Error: 'danger',
  Succeeded: 'success',
  Created: 'info',
  Closed: 'neutral',
  Due: 'info',
  Paid: 'success',
  Overdue: 'danger',
};

/** Coloured pill for any workflow status. The label is always text, so colour is never the only signal. */
@Component({
  selector: 'nbfc-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="badge" [class]="'badge badge-' + tone()">{{ label() }}</span>`,
})
export class StatusBadge {
  readonly value = input.required<string | null>();
  protected readonly tone = computed(() => TONES[this.value() ?? ''] ?? 'neutral');
  protected readonly label = computed(() => humanize(this.value()));
}

@Component({
  selector: 'nbfc-error',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (error(); as e) {
      <div class="alert alert-danger" role="alert">
        @if (e.allMessages.length > 1) {
          <strong>{{ e.message }}</strong>
          <ul>
            @for (m of e.allMessages; track m) {
              <li>{{ m }}</li>
            }
          </ul>
        } @else {
          {{ e.allMessages[0] }}
        }
      </div>
    }
  `,
})
export class ErrorAlert {
  readonly error = input<ApiError | null>(null);
}

@Component({
  selector: 'nbfc-paginator',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (totalCount() > 0) {
      <nav class="paginator" aria-label="Pagination">
        <span class="muted">{{ from() }}–{{ to() }} of {{ totalCount() }}</span>
        <button type="button" class="btn btn-ghost btn-sm" [disabled]="page() <= 1" (click)="pageChange.emit(page() - 1)">
          ‹ Prev
        </button>
        <span>Page {{ page() }} / {{ pages() }}</span>
        <button type="button" class="btn btn-ghost btn-sm" [disabled]="page() >= pages()" (click)="pageChange.emit(page() + 1)">
          Next ›
        </button>
      </nav>
    }
  `,
})
export class Paginator {
  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly totalCount = input.required<number>();
  readonly pageChange = output<number>();

  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.totalCount() / this.pageSize())));
  protected readonly from = computed(() => (this.page() - 1) * this.pageSize() + 1);
  protected readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.totalCount()));
}

@Component({
  selector: 'nbfc-spinner',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div class="spinner-row" role="status"><span class="spinner"></span>{{ label() }}</div>`,
})
export class Spinner {
  readonly label = input('Loading…');
}

/** Shows the first validation message for a control once the user has touched it (or tried to submit). */
@Component({
  selector: 'nbfc-field-error',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `@if (message(); as m) {<small class="field-error">{{ m }}</small>}`,
})
export class FieldError {
  readonly errors = input<Record<string, unknown> | null>(null);
  readonly show = input(false);
  readonly label = input('This field');

  protected readonly message = computed(() => {
    const e = this.errors();
    if (!this.show() || !e) return null;
    const l = this.label();
    if (e['required']) return `${l} is required.`;
    if (e['min']) return `${l} must be at least ${(e['min'] as { min: number }).min.toLocaleString('en-IN')}.`;
    if (e['max']) return `${l} must be at most ${(e['max'] as { max: number }).max.toLocaleString('en-IN')}.`;
    if (e['minlength']) return `${l} must be at least ${(e['minlength'] as { requiredLength: number }).requiredLength} characters.`;
    if (e['maxlength']) return `${l} must be at most ${(e['maxlength'] as { requiredLength: number }).requiredLength} characters.`;
    if (e['email']) return 'Enter a valid email address.';
    if (e['pattern']) return `${l} is not in the expected format.`;
    if (e['server']) return String(e['server']);
    const custom = Object.values(e).find((v) => typeof v === 'string');
    return (custom as string | undefined) ?? `${l} is invalid.`;
  });
}
