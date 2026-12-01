import { DatePipe, DecimalPipe, KeyValuePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { errorMessage } from '../../core/api/api-error';
import { AnalyticsApi, WorkloadApi } from '../../core/api/claims-api.service';
import { Market, MARKETS, OfficerPerformance, TeamWorkload } from '../../core/api/models';
import { AuthService } from '../../core/auth/auth.service';
import { Alert } from '../../shared/alert';

/**
 * Team view. Live load comes from the Claims API (/workload/team).
 * Managers also get 30-day performance from the Analytics service (eventually consistent).
 */
@Component({
  selector: 'app-team',
  imports: [DatePipe, DecimalPipe, KeyValuePipe, Alert],
  template: `
    <div class="page-head">
      <h1>Team workload</h1>
      @if (auth.isManager()) {
        <label class="inline">Market
          <select [value]="market()" (change)="setMarket($any($event.target).value)">
            @for (m of markets; track m) { <option [value]="m">{{ m }}</option> }
          </select>
        </label>
      }
    </div>
    <app-alert [message]="error()" />

    @if (team(); as t) {
      <div class="kpis">
        <div class="kpi"><span class="value">{{ t.unassigned }}</span><span class="label">Unassigned</span></div>
        <div class="kpi danger"><span class="value">{{ t.unassignedHighPriority }}</span><span class="label">Unassigned high priority</span></div>
        <div class="kpi"><span class="value small-value">{{ t.oldestUnassignedSubmittedAt ? (t.oldestUnassignedSubmittedAt | date: 'd MMM HH:mm') : '—' }}</span><span class="label">Oldest unassigned</span></div>
        <div class="kpi"><span class="value">{{ t.officers.length }}</span><span class="label">Officers with open claims</span></div>
      </div>

      <h2>Load by officer</h2>
      <table class="table card">
        <thead><tr><th>Officer</th><th class="num">Open</th><th class="num">SLA breached</th><th class="num">High priority</th><th class="num">Reserve held</th></tr></thead>
        <tbody>
          @for (o of t.officers; track o.officerId) {
            <tr [class.breach]="o.slaBreached > 0">
              <td>{{ o.officerName }}</td>
              <td class="num">{{ o.openClaims }}</td>
              <td class="num">{{ o.slaBreached }}</td>
              <td class="num">{{ o.highPriority }}</td>
              <td class="num">@for (r of o.reserveByCurrency | keyvalue; track r.key) { {{ r.value | number: '1.0-0' }} {{ r.key }} }</td>
            </tr>
          } @empty {
            <tr><td colspan="5" class="muted">No open claims assigned.</td></tr>
          }
        </tbody>
      </table>
    }

    @if (auth.isManager()) {
      <h2>Performance · last 30 days <span class="muted small">(analytics, near real-time)</span></h2>
      <table class="table card">
        <thead><tr><th>Officer</th><th class="num">Decided</th><th class="num">Approval rate</th><th class="num">Avg hours to decision</th><th class="num">SLA met</th><th class="num">Settled</th></tr></thead>
        <tbody>
          @for (p of performance(); track p.officerId) {
            <tr>
              <td>{{ nameOf(p.officerId) }}</td>
              <td class="num">{{ p.decided }}</td>
              <td class="num">{{ p.approvalRate * 100 | number: '1.0-0' }}%</td>
              <td class="num">{{ p.avgHoursToDecision | number: '1.0-1' }}</td>
              <td class="num" [class.warn]="p.slaMetRate < 0.9">{{ p.slaMetRate * 100 | number: '1.0-0' }}%</td>
              <td class="num">{{ p.settledAmount | number: '1.0-0' }} {{ p.currency ?? '' }}</td>
            </tr>
          } @empty {
            <tr><td colspan="6" class="muted">No decisions in this period yet.</td></tr>
          }
        </tbody>
      </table>
    }
  `,
})
export class TeamPage {
  private readonly workload = inject(WorkloadApi);
  private readonly analytics = inject(AnalyticsApi);
  protected readonly auth = inject(AuthService);

  protected readonly markets = MARKETS;
  protected readonly market = signal<Market>(this.auth.user()?.market ?? 'MY');
  protected readonly team = signal<TeamWorkload | null>(null);
  protected readonly performance = signal<OfficerPerformance[]>([]);
  protected readonly error = signal<string | null>(null);

  constructor() { this.load(); }

  protected setMarket(m: Market): void { this.market.set(m); this.load(); }

  protected nameOf(id: string): string {
    return this.team()?.officers.find(o => o.officerId === id)?.officerName ?? `Officer ${id.slice(0, 8)}`;
  }

  private load(): void {
    const m = this.auth.isManager() ? this.market() : undefined;
    this.workload.team(m).subscribe({ next: t => this.team.set(t), error: e => this.error.set(errorMessage(e)) });
    if (this.auth.isManager()) {
      this.analytics.performance(this.market()).subscribe({
        next: p => this.performance.set(p),
        error: () => this.performance.set([]),   // analytics is optional: the team view still works without it
      });
    }
  }
}
