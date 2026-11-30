import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { errorMessage } from '../../core/api/api-error';
import { ClaimsApi } from '../../core/api/claims-api.service';
import { ClaimType, Market, MARKET_CURRENCY, MARKETS } from '../../core/api/models';
import { Alert } from '../../shared/alert';

const today = () => new Date().toISOString().slice(0, 10);

@Component({
  selector: 'app-new-claim',
  imports: [ReactiveFormsModule, Alert],
  template: `
    <h1>Report an incident</h1>
    <p class="muted">Tell us what happened. You'll get a claim number straight away and can track progress here.</p>
    <app-alert [message]="error()" />

    <form class="card form-grid" [formGroup]="form" (ngSubmit)="submit()">
      <fieldset class="span-2 choice">
        <legend>What type of claim?</legend>
        <label><input type="radio" formControlName="type" value="Motor" /> Motor</label>
        <label><input type="radio" formControlName="type" value="Property" /> Property</label>
      </fieldset>

      <label>Country
        <select formControlName="market">
          @for (m of markets; track m) { <option [value]="m">{{ m }}</option> }
        </select>
      </label>
      <label>Policy number <input formControlName="policyNumber" placeholder="e.g. MY-MOT-000123" /></label>

      <label>Date of incident <input type="date" formControlName="incidentDate" [max]="maxDate" /></label>
      <label>Where did it happen? <input formControlName="incidentLocation" /></label>

      <label class="span-2">What happened?
        <textarea rows="5" formControlName="description" placeholder="Describe the incident and the damage"></textarea>
      </label>

      <label>Estimated loss ({{ currency() }})
        <input type="number" min="1" step="0.01" formControlName="estimatedLoss" />
      </label>

      <div class="span-2 actions">
        <button class="primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Submitting…' : 'Submit claim' }}</button>
      </div>
    </form>
  `,
})
export class NewClaimPage {
  private readonly api = inject(ClaimsApi);
  private readonly router = inject(Router);
  protected readonly markets = MARKETS;
  protected readonly maxDate = today();
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    type: ['Motor' as ClaimType, Validators.required],
    market: ['MY' as Market, Validators.required],
    policyNumber: ['', [Validators.required, Validators.maxLength(40)]],
    incidentDate: [today(), Validators.required],
    incidentLocation: ['', [Validators.required, Validators.maxLength(300)]],
    description: ['', [Validators.required, Validators.maxLength(4000)]],
    estimatedLoss: [0, [Validators.required, Validators.min(1)]],
  });

  private readonly market = toSignal(this.form.controls.market.valueChanges, { initialValue: this.form.controls.market.value });
  protected readonly currency = computed(() => MARKET_CURRENCY[this.market()]);

  protected submit(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.submit(this.form.getRawValue()).subscribe({
      next: c => void this.router.navigate(['/claims', c.id], { queryParams: { submitted: 1 } }),
      error: e => { this.error.set(errorMessage(e)); this.busy.set(false); },
    });
  }
}
