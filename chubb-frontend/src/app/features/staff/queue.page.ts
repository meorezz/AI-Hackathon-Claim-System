import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { errorMessage } from '../../core/api/api-error';
import { ClaimsApi } from '../../core/api/claims-api.service';
import { CLAIM_STATUSES, ClaimStatus, ClaimSummary } from '../../core/api/models';
import { AuthService } from '../../core/auth/auth.service';
import { Alert } from '../../shared/alert';
import { STAFF_STATUS_LABEL } from '../../shared/labels';
import { ClaimTable } from './claim-table';

type View = 'unassigned' | 'all';

/** Intake queue for the officer's market (high priority first, then FIFO), plus a browse view of all market claims. */
@Component({
  selector: 'app-queue',
  imports: [ClaimTable, Alert],
  template: `
    <div class="page-head">
      <h1>{{ view() === 'unassigned' ? 'Intake queue' : 'All claims' }} · {{ auth.user()?.market }}</h1>
      <div class="tabs">
        <button [class.active]="view() === 'unassigned'" (click)="setView('unassigned')">Unassigned ({{ view() === 'unassigned' ? total() : '…' }})</button>
        <button [class.active]="view() === 'all'" (click)="setView('all')">All market claims</button>
      </div>
    </div>
    <app-alert [message]="error()" />

    @if (view() === 'all') {
      <label class="inline">Status
        <select (change)="setStatus($any($event.target).value)">
          <option value="">Any</option>
          @for (s of statuses; track s) { <option [value]="s">{{ label[s] }}</option> }
        </select>
      </label>
    }

    <app-claim-table [claims]="claims()" [showPickUp]="view() === 'unassigned'" [busyId]="busyId()"
                     emptyText="The queue is empty. Nice work." (pickUp)="pickUp($event)" />

    @if (total() > claims().length) {
      <p class="muted small">Showing {{ claims().length }} of {{ total() }}.</p>
    }
  `,
})
export class QueuePage {
  private readonly api = inject(ClaimsApi);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);

  protected readonly statuses = CLAIM_STATUSES;
  protected readonly label = STAFF_STATUS_LABEL;
  protected readonly view = signal<View>('unassigned');
  protected readonly status = signal<ClaimStatus | undefined>(undefined);
  protected readonly claims = signal<ClaimSummary[]>([]);
  protected readonly total = signal(0);
  protected readonly busyId = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() { this.load(); }

  protected setView(v: View): void { this.view.set(v); this.status.set(undefined); this.load(); }
  protected setStatus(s: string): void { this.status.set((s || undefined) as ClaimStatus | undefined); this.load(); }

  protected pickUp(c: ClaimSummary): void {
    this.busyId.set(c.id);
    this.api.assign(c.id).subscribe({
      next: () => void this.router.navigate(['/claims', c.id]),
      error: e => {
        // 409/403: someone else got there first; refresh the queue
        this.error.set(errorMessage(e));
        this.busyId.set(null);
        this.load();
      },
    });
  }

  private load(): void {
    const q = this.view() === 'unassigned' ? { unassigned: true, pageSize: 50 } : { status: this.status(), pageSize: 50 };
    this.api.list(q).subscribe({
      next: r => { this.claims.set(r.items); this.total.set(r.total); },
      error: e => this.error.set(errorMessage(e)),
    });
  }
}
