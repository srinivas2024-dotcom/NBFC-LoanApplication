import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { AssessmentDto, InrPipe, StatusBadge } from '@nbfc/shared';

/** Read-only credit assessment: scorecard, affordability, bureau and the rule-by-rule outcome. */
@Component({
  selector: 'mfe-assessment-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, DecimalPipe, InrPipe, StatusBadge],
  template: `
    @let a = assessment();
    <section class="card">
      <div class="card-title">
        <h2>Credit assessment</h2>
        <nbfc-status [value]="a.outcome" />
      </div>

      <div class="grid grid-4" style="margin-bottom: 1rem">
        <div class="stat"><span class="stat-label">Risk grade</span><span class="stat-value">{{ a.riskGrade }}</span><span class="stat-sub">score {{ a.internalScore }} · {{ a.scorecardVersion }}</span></div>
        <div class="stat"><span class="stat-label">Eligible amount</span><span class="stat-value">{{ a.eligibleAmount | inr }}</span><span class="stat-sub">requested {{ a.requestedAmount | inr }}</span></div>
        <div class="stat"><span class="stat-label">{{ a.ltvPct !== null ? 'LTV' : 'FOIR' }}</span><span class="stat-value">{{ (a.ltvPct ?? a.foirPct) | number: '1.0-1' }}%</span><span class="stat-sub">{{ a.ltvPct !== null ? 'gold valuation ' : 'income ' }}{{ (a.goldValuation ?? a.monthlyIncome) | inr }}</span></div>
        <div class="stat"><span class="stat-label">Recommended rate</span><span class="stat-value">{{ a.recommendedRate | number: '1.2-2' }}%</span><span class="stat-sub">band {{ a.minRate }}–{{ a.maxRate }}%</span></div>
      </div>

      <dl class="kv" style="margin-bottom: 1rem">
        <dt>Proposed EMI</dt><dd>{{ a.proposedEmi | inr }} / month over {{ a.tenureMonths }} months</dd>
        <dt>Existing EMIs</dt><dd>{{ a.existingEmi | inr }} / month</dd>
        <dt>Assessed</dt><dd>{{ a.assessedAt | date: 'dd MMM yyyy, h:mm a' }}</dd>
      </dl>

      <h3>Bureau ({{ a.bureau.bureau }})</h3>
      <div class="grid grid-4" style="margin-bottom: 1rem">
        <div class="stat"><span class="stat-label">Score</span><span class="stat-value">{{ a.bureau.score ?? 'NTC' }}</span></div>
        <div class="stat"><span class="stat-label">Active accounts</span><span class="stat-value">{{ a.bureau.activeAccounts }}</span><span class="stat-sub">outstanding {{ a.bureau.totalOutstanding | inr: 'compact' }}</span></div>
        <div class="stat"><span class="stat-label">Max DPD (12m)</span><span class="stat-value">{{ a.bureau.maxDpd12M }}</span><span class="stat-sub">overdue {{ a.bureau.overdueAmount | inr }}</span></div>
        <div class="stat"><span class="stat-label">Enquiries (6m)</span><span class="stat-value">{{ a.bureau.enquiries6M }}</span>
          @if (a.bureau.hasWriteOff) { <span class="badge badge-danger">Write-off on record</span> }</div>
      </div>

      <h3>Policy rules <span class="muted" style="font-weight: 400">· {{ counts().fail }} fail, {{ counts().refer }} refer, {{ counts().pass }} pass</span></h3>
      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Rule</th><th>Result</th><th>Detail</th></tr></thead>
          <tbody>
            @for (r of sortedRules(); track r.rule) {
              <tr><td>{{ r.rule }}</td><td><nbfc-status [value]="r.result" /></td><td>{{ r.detail }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </section>
  `,
})
export class AssessmentPanel {
  readonly assessment = input.required<AssessmentDto>();

  private static readonly ORDER = { Fail: 0, Refer: 1, Pass: 2 } as const;
  protected readonly sortedRules = computed(() =>
    [...this.assessment().rules].sort((a, b) => AssessmentPanel.ORDER[a.result] - AssessmentPanel.ORDER[b.result]),
  );
  protected readonly counts = computed(() => {
    const rules = this.assessment().rules;
    return {
      fail: rules.filter((r) => r.result === 'Fail').length,
      refer: rules.filter((r) => r.result === 'Refer').length,
      pass: rules.filter((r) => r.result === 'Pass').length,
    };
  });
}
