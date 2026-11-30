import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { errorMessage } from '../../core/api/api-error';
import { ClaimsApi } from '../../core/api/claims-api.service';
import { ClaimSummary } from '../../core/api/models';
import { Alert } from '../../shared/alert';
import { StatusBadge } from '../../shared/status-badge';

@Component({
  selector: 'app-my-claims',
  imports: [RouterLink, DatePipe, DecimalPipe, StatusBadge, Alert],
  template: `
    <div class="page-head">
      <h1>My claims</h1>
      <a class="button primary" routerLink="/claims/new">Report an incident</a>
    </div>
    <app-alert [message]="error()" />

    @if (loading()) {
      <p class="muted">Loading…</p>
    } @else if (claims().length === 0) {
      <div class="card empty">
        <p>You haven't reported any claims yet.</p>
        <a class="button primary" routerLink="/claims/new">Report an incident</a>
      </div>
    } @else {
      <div class="list">
        @for (c of claims(); track c.id) {
          <a class="card claim-row" [routerLink]="['/claims', c.id]">
            <div>
              <strong>{{ c.claimNumber }}</strong>
              <span class="muted"> · {{ c.type }} · {{ c.market }}</span>
              <div class="muted small">Reported {{ c.submittedAt | date: 'mediumDate' }} · last update {{ c.updatedAt | date: 'short' }}</div>
            </div>
            <div class="right">
              @if (c.status === 'AwaitingInformation') { <span class="badge action">Action needed</span> }
              <app-status-badge [status]="c.status" />
              <div class="muted small">{{ c.estimatedLoss | number: '1.0-0' }} {{ c.currency }}</div>
            </div>
          </a>
        }
      </div>
    }
  `,
})
export class MyClaimsPage {
  private readonly api = inject(ClaimsApi);
  protected readonly claims = signal<ClaimSummary[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.list({ pageSize: 100 }).subscribe({
      next: r => { this.claims.set(r.items); this.loading.set(false); },
      error: e => { this.error.set(errorMessage(e)); this.loading.set(false); },
    });
  }
}
