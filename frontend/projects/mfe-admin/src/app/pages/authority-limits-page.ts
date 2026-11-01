import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiError, AuthorityLimitDto, CreditApi, ErrorAlert, HumanizePipe, InrPipe, Spinner, StatusBadge, ToastService } from '@nbfc/shared';

interface Draft {
  maxAmount: number;
  maxRiskGrade: string;
  isActive: boolean;
}

/** Admin: delegated credit authority — the largest amount / worst grade a role may approve per product. */
@Component({
  selector: 'mfe-authority-limits-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert],
  template: `
    <main class="page page-narrow">
      <header class="page-header">
        <div>
          <h1>Delegated authority limits</h1>
          <p class="muted">A Credit Manager can approve only within these limits (grade A best … E worst).</p>
        </div>
      </header>
      <nbfc-error [error]="error()" />
      @if (!limits()) {
        <nbfc-spinner />
      } @else {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Role</th><th>Product</th><th class="num">Max amount</th><th>Worst grade</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (l of limits(); track l.id) {
                @if (editing() === l.id) {
                  <tr>
                    <td>{{ l.role | humanize }}</td>
                    <td class="mono">{{ l.productCode }}</td>
                    <td><input type="number" min="1" [(ngModel)]="draft.maxAmount" style="width: 9rem" aria-label="Max amount" /></td>
                    <td>
                      <select [(ngModel)]="draft.maxRiskGrade" aria-label="Worst risk grade">
                        @for (g of grades; track g) { <option [value]="g">{{ g }}</option> }
                      </select>
                    </td>
                    <td><label class="check" style="margin: 0"><input type="checkbox" [(ngModel)]="draft.isActive" />Active</label></td>
                    <td class="right nowrap">
                      <button type="button" class="btn btn-secondary btn-sm" (click)="editing.set(null)">Cancel</button>
                      <button type="button" class="btn btn-primary btn-sm" [disabled]="busy() || !(draft.maxAmount > 0)" (click)="save(l)">Save</button>
                    </td>
                  </tr>
                } @else {
                  <tr>
                    <td>{{ l.role | humanize }}</td>
                    <td class="mono">{{ l.productCode }}</td>
                    <td class="num">{{ l.maxAmount | inr }}</td>
                    <td><strong>{{ l.maxRiskGrade }}</strong></td>
                    <td><nbfc-status [value]="l.isActive ? 'Active' : 'Inactive'" /></td>
                    <td class="right"><button type="button" class="btn btn-ghost btn-sm" (click)="startEdit(l)">Edit</button></td>
                  </tr>
                }
              } @empty {
                <tr><td colspan="6" class="empty">No authority limits configured.</td></tr>
              }
            </tbody>
          </table>
        </div>
      }
    </main>
  `,
})
export class AuthorityLimitsPage implements OnInit {
  private readonly credit = inject(CreditApi);
  private readonly toasts = inject(ToastService);

  protected readonly grades = ['A', 'B', 'C', 'D', 'E'];
  protected readonly limits = signal<AuthorityLimitDto[] | null>(null);
  protected readonly error = signal<ApiError | null>(null);
  protected readonly editing = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected draft: Draft = { maxAmount: 0, maxRiskGrade: 'C', isActive: true };

  ngOnInit(): void {
    this.credit.authorityLimits().subscribe({ next: (l) => this.limits.set(l), error: (e: ApiError) => this.error.set(e) });
  }

  startEdit(l: AuthorityLimitDto): void {
    this.draft = { maxAmount: l.maxAmount, maxRiskGrade: l.maxRiskGrade, isActive: l.isActive };
    this.editing.set(l.id);
  }

  save(l: AuthorityLimitDto): void {
    this.busy.set(true);
    this.credit.updateAuthorityLimit(l.id, this.draft).subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.editing.set(null);
        this.limits.update((list) => list?.map((x) => (x.id === updated.id ? updated : x)) ?? null);
        this.toasts.success(`Limit for ${l.productCode} updated.`);
      },
      error: (e: ApiError) => {
        this.busy.set(false);
        this.toasts.error(e.message);
      },
    });
  }
}
