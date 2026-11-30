import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { errorMessage } from '../../core/api/api-error';
import { WorkloadApi } from '../../core/api/claims-api.service';
import { MyWorkload } from '../../core/api/models';
import { Alert } from '../../shared/alert';
import { ClaimTable } from './claim-table';

type Filter = 'all' | 'breached' | 'decide' | 'waiting';

/** "What should I work on next?" Live from the Claims API, sorted breached → high priority → due soonest. */
@Component({
  selector: 'app-workload',
  imports: [RouterLink, ClaimTable, Alert],
  template: `
    <div class="page-head">
      <h1>My workload</h1>
      <a class="button" routerLink="/queue">Pick up new claims →</a>
    </div>
    <app-alert [message]="error()" />

    @if (data(); as w) {
      <div class="kpis">
        <button class="kpi" [class.active]="filter() === 'all'" (click)="filter.set('all')">
          <span class="value">{{ w.openClaims }}</span><span class="label">Open claims</span>
        </button>
        <button class="kpi danger" [class.active]="filter() === 'breached'" (click)="filter.set('breached')">
          <span class="value">{{ w.slaBreached }}</span><span class="label">SLA breached</span>
        </button>
        <div class="kpi warn"><span class="value">{{ w.dueWithin24h }}</span><span class="label">Due in 24h</span></div>
        <button class="kpi" [class.active]="filter() === 'decide'" (click)="filter.set('decide')">
          <span class="value">{{ w.readyForDecision }}</span><span class="label">Ready for decision</span>
        </button>
        <button class="kpi muted-kpi" [class.active]="filter() === 'waiting'" (click)="filter.set('waiting')">
          <span class="value">{{ w.awaitingClaimant }}</span><span class="label">Waiting on claimant</span>
        </button>
      </div>

      <app-claim-table [claims]="visible()" emptyText="No claims in this view. Pick some up from the queue." />
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class WorkloadPage {
  private readonly api = inject(WorkloadApi);
  protected readonly data = signal<MyWorkload | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly filter = signal<Filter>('all');

  protected readonly visible = computed(() => {
    const claims = this.data()?.claims ?? [];
    switch (this.filter()) {
      case 'breached': return claims.filter(c => c.slaBreached);
      case 'decide': return claims.filter(c => c.status === 'Assessed');
      case 'waiting': return claims.filter(c => c.status === 'AwaitingInformation');
      default: return claims;
    }
  });

  constructor() {
    this.api.mine().subscribe({ next: w => this.data.set(w), error: e => this.error.set(errorMessage(e)) });
  }
}
