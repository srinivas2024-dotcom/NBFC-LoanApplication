import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Spinner } from '@nbfc/shared';
import { BankAccountForm, KycDetailsForm, PersonalDetailsForm } from '../components/customer-forms';
import { Readiness, ReadinessService } from '../readiness';

@Component({
  selector: 'mfe-profile-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Spinner, PersonalDetailsForm, KycDetailsForm, BankAccountForm],
  template: `
    <main class="page page-narrow">
      <header class="page-header">
        <div>
          <h1>Profile &amp; KYC</h1>
          <p class="muted">Required once before your first loan application. You can also fill these in while applying.</p>
        </div>
        @if (r()?.ready) {
          <a class="btn btn-primary" routerLink="../new">Apply for a loan</a>
        }
      </header>

      @if (r(); as r) {
        @if (!r.customer) {
          <div class="alert alert-info">
            We are still setting up your customer record. This usually takes a few seconds.
            <button type="button" class="btn btn-ghost btn-sm" (click)="refresh()">Check again</button>
          </div>
        }
        <div class="stack">
          <mfe-personal-details-form [readiness]="r" heading="1. Personal details" (saved)="refresh()" />
          <mfe-kyc-details-form [readiness]="r" heading="2. KYC (PAN & Aadhaar)" (saved)="refresh()" />
          <mfe-bank-account-form [readiness]="r" heading="3. Bank account for disbursal" (saved)="refresh()" />
        </div>
      } @else {
        <nbfc-spinner />
      }
    </main>
  `,
})
export class ProfilePage implements OnInit {
  private readonly readiness = inject(ReadinessService);
  protected readonly r = signal<Readiness | null>(null);

  ngOnInit(): void {
    this.refresh();
  }

  refresh(): void {
    this.readiness.load().subscribe((r) => this.r.set(r));
  }
}
