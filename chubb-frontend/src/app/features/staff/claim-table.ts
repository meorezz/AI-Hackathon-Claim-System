import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ClaimSummary } from '../../core/api/models';
import { StatusBadge } from '../../shared/status-badge';

/** Staff claim list used by Queue and My workload. */
@Component({
  selector: 'app-claim-table',
  imports: [RouterLink, DatePipe, DecimalPipe, StatusBadge],
  template: `
    @if (claims().length === 0) {
      <div class="card empty"><p>{{ emptyText() }}</p></div>
    } @else {
      <table class="table card">
        <thead>
          <tr>
            <th>Claim</th><th>Type</th><th>Status</th><th class="num">Reserve</th><th>Reported</th><th>SLA due</th>
            @if (showPickUp()) { <th></th> }
          </tr>
        </thead>
        <tbody>
          @for (c of claims(); track c.id) {
            <tr [class.breach]="c.slaBreached">
              <td>
                <a [routerLink]="['/claims', c.id]">{{ c.claimNumber }}</a>
                @if (c.priority === 'High') { <span class="badge high">High</span> }
              </td>
              <td>{{ c.type }}</td>
              <td><app-status-badge [status]="c.status" [staff]="true" /></td>
              <td class="num">{{ c.reserveAmount | number: '1.0-0' }} {{ c.currency }}</td>
              <td>{{ c.submittedAt | date: 'd MMM, HH:mm' }}</td>
              <td>
                @if (c.slaBreached) { <span class="badge breach">Breached</span> }
                @else { {{ c.slaDueAt | date: 'd MMM, HH:mm' }} }
              </td>
              @if (showPickUp()) {
                <td><button class="primary small" [disabled]="busyId() === c.id" (click)="pickUp.emit(c)">Pick up</button></td>
              }
            </tr>
          }
        </tbody>
      </table>
    }
  `,
})
export class ClaimTable {
  readonly claims = input.required<ClaimSummary[]>();
  readonly showPickUp = input(false);
  readonly busyId = input<string | null>(null);
  readonly emptyText = input('Nothing here.');
  readonly pickUp = output<ClaimSummary>();
}
