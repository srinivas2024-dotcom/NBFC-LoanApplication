import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService, humanize, Role } from '@nbfc/shared';

interface NavItem {
  label: string;
  link: string;
  roles: Role[];
  exact?: boolean;
}

/** Every menu entry is filtered by role; the route guards enforce the same rules for typed-in URLs. */
const NAV: NavItem[] = [
  { label: 'My applications', link: '/applications', roles: ['Customer'], exact: true },
  { label: 'Apply for a loan', link: '/applications/new', roles: ['Customer'] },
  { label: 'My loans', link: '/applications/loans', roles: ['Customer'] },
  { label: 'Profile & KYC', link: '/applications/profile', roles: ['Customer'] },
  { label: 'Review queue', link: '/review', roles: ['LoanOfficer', 'CreditManager'], exact: true },
  { label: 'KYC reviews', link: '/review/kyc', roles: ['LoanOfficer', 'CreditManager'] },
  { label: 'Loan accounts', link: '/review/loan-accounts', roles: ['LoanOfficer', 'CreditManager'] },
  { label: 'All applications', link: '/review/applications', roles: ['LoanOfficer', 'CreditManager'] },
  { label: 'Dashboard', link: '/admin', roles: ['Admin', 'CreditManager'], exact: true },
  { label: 'Users', link: '/admin/users', roles: ['Admin'] },
  { label: 'Products', link: '/admin/products', roles: ['Admin'] },
  { label: 'Authority limits', link: '/admin/authority-limits', roles: ['Admin'] },
];

@Component({
  selector: 'app-shell-layout',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <div class="topbar-inner">
        <a class="brand" routerLink="/"><span class="brand-mark">₹</span> NBFC Lending</a>
        <nav class="nav" aria-label="Main">
          @for (item of nav(); track item.link) {
            <a [routerLink]="item.link" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: !!item.exact }">
              {{ item.label }}
            </a>
          }
        </nav>
        @if (auth.user(); as user) {
          <div class="user-menu">
            <div>
              <div class="user-name">{{ user.fullName }}</div>
              <div class="user-role">{{ roleLabel() }}</div>
            </div>
            <button type="button" class="btn btn-secondary btn-sm" (click)="auth.logout()">Sign out</button>
          </div>
        }
      </div>
    </header>
    <router-outlet />
  `,
})
export class ShellLayout {
  protected readonly auth = inject(AuthService);
  protected readonly nav = computed(() => NAV.filter((n) => this.auth.hasAnyRole(...n.roles)));
  protected readonly roleLabel = computed(() => this.auth.roles().map(humanize).join(', '));
}
