import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { errorMessage } from '../../core/api/api-error';
import { AnalyticsApi } from '../../core/api/claims-api.service';
import { AgeingBucket, ExposureReport, Market, MARKETS } from '../../core/api/models';
import { Alert } from '../../shared/alert';

const BUCKETS = ['0-7d', '8-30d', '31-90d', '90d+'];

/**
 * Outstanding liability from the Analytics service. Figures stay in local currency
 * (no FX), so each market × line is shown in its own currency and never summed across currencies.
 */
@Component({
  selector: 'app-exposure',
  imports: [DatePipe, DecimalPipe, Alert],
  template: `
    <div class="page-head">
      <div>
        <h1>Liability exposure</h1>
        @if (report(); as r) {
          <p class="muted small">Data as of {{ r.dataFreshAsOf ? (r.dataFreshAsOf | date: 'medium') : '—' }} (updated from claim events within seconds)</p>
        }
      </div>
      <label class="inline">Market
        <select (change)="setMarket($any($event.target).value)">
          <option value="">All APAC</option>
          @for (m of markets; track m) { <option [value]="m">{{ m }}</option> }
        </select>
      </label>
    </div>
    <app-alert [message]="error()" />

    @if (report(); as r) {
      <div class="kpis">
        <div class="kpi"><span class="value">{{ totals().open }}</span><span class="label">Open claims</span></div>
        <div class="kpi danger"><span class="value">{{ totals().high }}</span><span class="label">High priority</span></div>
        <div class="kpi"><span class="value">{{ r.rows.length }}</span><span class="label">Market × line segments</span></div>
      </div>

      <table class="table card">
        <thead>
          <tr>
            <th>Market</th><th>Line</th><th class="num">Open</th><th class="num">High</th>
            <th class="num">Total reserve</th><th class="num">Approved, unpaid</th><th class="num">Unassessed estimate</th>
          </tr>
        </thead>
        <tbody>
          @for (x of r.rows; track x.market + x.claimType) {
            <tr>
              <td>{{ x.market }}</td>
              <td>{{ x.claimType }}</td>
              <td class="num">{{ x.openClaims }}</td>
              <td class="num">{{ x.highPriority }}</td>
              <td class="num"><strong>{{ x.totalReserve | number: '1.0-0' }}</strong> {{ x.currency }}</td>
              <td class="num">{{ x.approvedUnpaid | number: '1.0-0' }} {{ x.currency }}</td>
              <td class="num">{{ x.unassessedEstimate | number: '1.0-0' }} {{ x.currency }}</td>
            </tr>
          } @empty {
            <tr><td colspan="7" class="muted">No open claims.</td></tr>
          }
        </tbody>
      </table>
      <p class="muted small">
        <strong>Approved, unpaid</strong> is committed money. <strong>Unassessed estimate</strong> is still based on the claimant's own figure (lower confidence).
      </p>

      <h2>Ageing of the open book</h2>
      <table class="table card">
        <thead><tr><th>Market</th>@for (b of buckets; track b) { <th class="num">{{ b }}</th> }</tr></thead>
        <tbody>
          @for (row of ageingRows(); track row.market) {
            <tr>
              <td>{{ row.market }}</td>
              @for (b of buckets; track b) {
                <td class="num" [class.warn]="b === '90d+' && row.cells[b]?.count">
                  @if (row.cells[b]; as cell) { {{ cell.count }} · {{ cell.reserve | number: '1.0-0' }} {{ cell.currency }} } @else { — }
                </td>
              }
            </tr>
          }
        </tbody>
      </table>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class ExposurePage {
  private readonly api = inject(AnalyticsApi);
  protected readonly markets = MARKETS;
  protected readonly buckets = BUCKETS;
  protected readonly report = signal<ExposureReport | null>(null);
  protected readonly ageing = signal<AgeingBucket[]>([]);
  protected readonly error = signal<string | null>(null);
  private market: Market | undefined;

  protected readonly totals = computed(() => {
    const rows = this.report()?.rows ?? [];
    return { open: rows.reduce((s, r) => s + r.openClaims, 0), high: rows.reduce((s, r) => s + r.highPriority, 0) };
  });

  protected readonly ageingRows = computed(() => {
    const byMarket = new Map<string, Record<string, AgeingBucket>>();
    for (const a of this.ageing()) {
      const cells = byMarket.get(a.market) ?? {};
      cells[a.bucket] = a;
      byMarket.set(a.market, cells);
    }
    return [...byMarket.entries()].map(([market, cells]) => ({ market, cells }));
  });

  constructor() { this.load(); }

  protected setMarket(m: string): void { this.market = (m || undefined) as Market | undefined; this.load(); }

  private load(): void {
    this.error.set(null);
    this.api.exposure(this.market).subscribe({
      next: r => this.report.set(r),
      error: e => this.error.set(`${errorMessage(e)} (Is the Analytics service running on :5090?)`),
    });
    this.api.ageing(this.market).subscribe({ next: a => this.ageing.set(a), error: () => this.ageing.set([]) });
  }
}
