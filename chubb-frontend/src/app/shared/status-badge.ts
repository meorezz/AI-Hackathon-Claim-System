import { Component, computed, input } from '@angular/core';
import { ClaimStatus } from '../core/api/models';
import { STAFF_STATUS_LABEL, STATUS_LABEL } from './labels';

@Component({
  selector: 'app-status-badge',
  template: `<span class="badge" [attr.data-status]="status()">{{ label() }}</span>`,
})
export class StatusBadge {
  readonly status = input.required<ClaimStatus>();
  readonly staff = input(false);
  protected readonly label = computed(() => (this.staff() ? STAFF_STATUS_LABEL : STATUS_LABEL)[this.status()]);
}
