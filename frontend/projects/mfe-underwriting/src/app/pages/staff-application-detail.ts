import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';
import {
  ApiError,
  ApplicationDetailDto,
  ApplicationDocumentsPanel,
  AssessmentDto,
  AuthService,
  CreditApi,
  ErrorAlert,
  HumanizePipe,
  InrPipe,
  LoanAccountPanel,
  LoansApi,
  Spinner,
  StatusBadge,
} from '@nbfc/shared';
import { AssessmentPanel } from '../components/assessment-panel';
import { GoldValuationForm } from '../components/gold-valuation-form';

/** Statuses in which the branch can still (re)value gold — before the credit assessment consumes it. */
const VALUATION_OPEN = new Set(['Submitted', 'KycPending', 'KycManualReview']);

@Component({
  selector: 'mfe-staff-application-detail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    RouterLink, DatePipe, DecimalPipe, InrPipe, HumanizePipe, StatusBadge, Spinner, ErrorAlert, LoanAccountPanel, AssessmentPanel, GoldValuationForm,
    ApplicationDocumentsPanel,
  ],
  template: `
    <main class="page">
      <div class="breadcrumb"><a routerLink="/review/applications">All applications</a> / {{ app()?.summary?.applicationNumber ?? '…' }}</div>
      <nbfc-error [error]="error()" />
      @if (!app() && !error()) {
        <nbfc-spinner />
      }

      @if (app(); as a) {
        <header class="page-header">
          <div>
            <h1 class="row"><span class="mono">{{ a.summary.applicationNumber }}</span><nbfc-status [value]="a.summary.status" /></h1>
            <p class="muted">
              {{ a.summary.productCode }} · {{ a.summary.requestedAmount | inr }} · {{ a.summary.tenureMonths }} months ·
              workflow {{ a.workflowState | humanize }}
            </p>
          </div>
        </header>

        <div class="split">
          <div class="stack">
            @if (a.summary.status === 'KycManualReview') {
              <div class="alert alert-warn" style="margin: 0">
                Waiting on a manual KYC decision. <a routerLink="/review/kyc">Open the KYC review queue</a> to approve or reject it.
              </div>
            }
            @if (a.summary.status === 'DisbursementPending' || a.summary.status === 'Disbursed') {
              <nbfc-loan-account [applicationId]="a.summary.id" [applicationStatus]="a.summary.status" />
            }
            @if (a.summary.status !== 'Draft') {
              <nbfc-application-documents [applicationId]="a.summary.id" [applicationStatus]="a.summary.status" />
            }
            @if (canValueGold()) {
              <mfe-gold-valuation-form [applicationId]="a.summary.id" (saved)="app.set($event)" />
            }
            @if (assessment(); as assessed) {
              <mfe-assessment-panel [assessment]="assessed" />
            }
            <section class="card">
              <h2>Applicant</h2>
              <dl class="kv">
                <dt>Customer id</dt><dd class="mono">{{ a.summary.customerId }}</dd>
                <dt>Purpose</dt><dd>{{ a.purpose }}</dd>
                <dt>Employment</dt><dd>{{ a.applicant.employmentType | humanize }} · {{ a.applicant.employerName ?? a.applicant.businessName }}</dd>
                <dt>Monthly income</dt><dd>{{ a.applicant.monthlyIncome | inr }}</dd>
                <dt>Obligations</dt><dd>{{ a.applicant.monthlyObligations | inr }}</dd>
                <dt>Residence</dt><dd>{{ a.applicant.residenceType | humanize }}, {{ a.applicant.yearsAtResidence }} yrs</dd>
              </dl>
            </section>
            @if (a.gold; as g) {
              <section class="card">
                <div class="card-title"><h2>Gold pledge</h2><nbfc-status [value]="g.status" /></div>
                <dl class="kv" style="margin-bottom: 1rem">
                  <dt>Packet</dt><dd class="mono">{{ g.packetNumber ?? '—' }}</dd>
                  <dt>Weight</dt><dd>{{ g.totalGrossWeightGrams | number: '1.0-3' }} g gross / {{ g.totalNetWeightGrams | number: '1.0-3' }} g net</dd>
                  <dt>Valuation</dt><dd>{{ g.valuationAmount | inr }} @ {{ g.ratePerGram22K | inr }}/g (22K)</dd>
                  <dt>Valued</dt><dd>{{ g.valuedAt | date: 'dd MMM yyyy, h:mm a' }} · {{ g.branchCode }}</dd>
                </dl>
                @if (g.items.length) {
                  <div class="table-wrap">
                    <table class="table">
                      <thead><tr><th>Item</th><th class="num">Qty</th><th class="num">Net g</th><th class="num">Karat</th><th class="num">Value</th></tr></thead>
                      <tbody>
                        @for (it of g.items; track $index) {
                          <tr><td>{{ it.itemType }}</td><td class="num">{{ it.quantity }}</td><td class="num">{{ it.netWeightGrams | number: '1.0-3' }}</td><td class="num">{{ it.purityKarat }}</td><td class="num">{{ it.itemValue | inr }}</td></tr>
                        }
                      </tbody>
                    </table>
                  </div>
                }
              </section>
            }
          </div>

          <aside class="stack">
            @if (a.sanction; as s) {
              <section class="card">
                <div class="card-title"><h3>Sanction</h3><nbfc-status [value]="s.status" /></div>
                <dl class="kv">
                  <dt>Number</dt><dd class="mono">{{ s.sanctionNumber }}</dd>
                  <dt>Amount</dt><dd>{{ s.sanctionedAmount | inr }}</dd>
                  <dt>Rate / APR</dt><dd>{{ s.interestRateAnnual }}% / {{ s.apr | number: '1.2-2' }}%</dd>
                  <dt>Instalment</dt><dd>{{ s.installmentAmount | inr: 'paise' }}</dd>
                  <dt>Expires</dt><dd>{{ s.expiresAt | date: 'dd MMM yyyy' }}</dd>
                </dl>
              </section>
            }
            <section class="card">
              <h3>History</h3>
              <ol class="timeline">
                @for (h of history(); track h.changedAt + h.toStatus) {
                  <li>
                    <nbfc-status [value]="h.toStatus" />
                    <div class="muted" style="font-size: .8rem">{{ h.changedAt | date: 'dd MMM, h:mm a' }} · {{ h.changedBy }}</div>
                    @if (h.reason) { <div style="font-size: .85rem">{{ h.reason }}</div> }
                  </li>
                }
              </ol>
            </section>
          </aside>
        </div>
      }
    </main>
  `,
})
export class StaffApplicationDetailPage {
  private readonly loans = inject(LoansApi);
  private readonly credit = inject(CreditApi);
  private readonly auth = inject(AuthService);

  readonly id = input.required<string>();

  protected readonly app = signal<ApplicationDetailDto | null>(null);
  protected readonly assessment = signal<AssessmentDto | null>(null);
  protected readonly error = signal<ApiError | null>(null);

  protected readonly history = computed(() => [...(this.app()?.history ?? [])].reverse());
  protected readonly canValueGold = computed(() => {
    const a = this.app();
    return !!a && a.summary.productType === 'Gold' && VALUATION_OPEN.has(a.summary.status) && this.auth.hasAnyRole('LoanOfficer');
  });

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => {
        this.error.set(null);
        this.loans.get(id).subscribe({ next: (a) => this.app.set(a), error: (e: ApiError) => this.error.set(e) });
        // No assessment yet (404) before the credit check runs.
        this.credit.assessment(id).pipe(catchError(() => of(null))).subscribe((a) => this.assessment.set(a));
      });
    });
  }
}
