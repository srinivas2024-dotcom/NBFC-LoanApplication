import { inject, Injectable, signal } from '@angular/core';
import { catchError, forkJoin, map, Observable, of, tap } from 'rxjs';
import { BankAccountDto, CustomerDto, CustomersApi } from '@nbfc/shared';

export interface Readiness {
  customer: CustomerDto | null;
  accounts: BankAccountDto[];
  profileComplete: boolean;
  kycSubmitted: boolean;
  bankVerified: boolean;
  ready: boolean;
}

/**
 * The Loans service refuses to submit an application until the customer's profile, KYC details and a verified
 * bank account exist. Checking up front lets the form show a checklist instead of a late server error.
 */
@Injectable({ providedIn: 'root' })
export class ReadinessService {
  private readonly customers = inject(CustomersApi);
  readonly current = signal<Readiness | null>(null);

  load(): Observable<Readiness> {
    // A brand-new customer's profile is created asynchronously from the UserRegistered event, so 404 means "not yet".
    const me = this.customers.me().pipe(catchError(() => of(null)));
    const accounts = this.customers.bankAccounts().pipe(catchError(() => of([] as BankAccountDto[])));
    return forkJoin([me, accounts]).pipe(
      map(([customer, accts]) => {
        const profileComplete = !!customer?.profileComplete;
        const kycSubmitted = !!customer?.kycDetailsSubmitted;
        const bankVerified = accts.some((a) => a.verificationStatus === 'Verified');
        return { customer, accounts: accts, profileComplete, kycSubmitted, bankVerified, ready: profileComplete && kycSubmitted && bankVerified };
      }),
      tap((r) => this.current.set(r)),
    );
  }
}
