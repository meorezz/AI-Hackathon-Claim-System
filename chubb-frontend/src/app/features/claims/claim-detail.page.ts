import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, Subscription, timer } from 'rxjs';
import { environment } from '../../../environments/environment';
import { errorMessage, isConflict } from '../../core/api/api-error';
import { ClaimsApi } from '../../core/api/claims-api.service';
import { ClaimDetail } from '../../core/api/models';
import { AuthService } from '../../core/auth/auth.service';
import { Alert } from '../../shared/alert';
import { CLAIMANT_STEPS, EVENT_LABEL } from '../../shared/labels';
import { StatusBadge } from '../../shared/status-badge';

type Panel = 'none' | 'info' | 'assess' | 'approve' | 'reject' | 'settle';

/**
 * One page, two views. The server already strips staff-only fields for claimants;
 * the UI decides which actions to show from status + ownership + role.
 *
 * Async handling: the page re-fetches every environment.claimRefreshMs, so a decision
 * made by the other party shows up without a manual refresh. A 409 (someone else changed
 * the claim) reloads the latest version and tells the user.
 */
@Component({
  selector: 'app-claim-detail',
  imports: [DatePipe, DecimalPipe, RouterLink, ReactiveFormsModule, StatusBadge, Alert],
  templateUrl: './claim-detail.page.html',
})
export class ClaimDetailPage {
  /** Route param :id (withComponentInputBinding). */
  readonly id = input.required<string>();
  /** ?submitted=1 after a claimant files a claim. */
  readonly submitted = input<string | undefined>();

  private readonly api = inject(ClaimsApi);
  protected readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly claim = signal<ClaimDetail | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly panel = signal<Panel>('none');
  protected readonly lastLoaded = signal<Date | null>(null);

  protected readonly steps = CLAIMANT_STEPS;
  protected readonly eventLabel = (t: string) => EVENT_LABEL[t] ?? t;

  // ---- role / ownership ----
  protected readonly isStaff = this.auth.isStaff;
  private readonly me = computed(() => this.auth.user()?.id ?? null);
  protected readonly ownedByMe = computed(() => !!this.claim() && this.claim()!.assignedOfficerId === this.me());
  protected readonly canAct = computed(() => this.isStaff() && (this.ownedByMe() || this.auth.isManager()));
  protected readonly isOpen = computed(() => {
    const s = this.claim()?.status;
    return !!s && s !== 'Rejected' && s !== 'Settled';
  });
  protected readonly openRequests = computed(() => this.claim()?.informationRequests.filter(r => !r.respondedAt) ?? []);
  protected readonly answeredRequests = computed(() => this.claim()?.informationRequests.filter(r => r.respondedAt) ?? []);
  protected readonly approvalLimit = computed(() => this.auth.user()?.approvalLimit ?? null);
  /** Method, not computed: FormControl values aren't signals. */
  protected overLimit(): boolean {
    const limit = this.approvalLimit();
    return !this.auth.isManager() && limit !== null && (this.amount.value ?? 0) > limit;
  }

  // ---- forms ----
  protected readonly question = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  protected readonly reserve = new FormControl<number | null>(null, [Validators.required, Validators.min(0)]);
  protected readonly notes = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  protected readonly amount = new FormControl<number | null>(null, [Validators.required, Validators.min(1)]);
  protected readonly reason = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  protected readonly paymentRef = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  protected readonly answers: Record<string, FormControl<string>> = {};

  private poll?: Subscription;

  constructor() {
    // (Re)start loading + polling whenever the route id changes.
    effect(() => {
      const id = this.id();
      this.poll?.unsubscribe();
      this.poll = timer(0, environment.claimRefreshMs)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe(() => this.load(id));
    });
    effect(() => {
      if (this.submitted()) this.notice.set('Your claim has been received. We will email you at each step.');
    });
  }

  protected answerControl(requestId: string): FormControl<string> {
    return (this.answers[requestId] ??= new FormControl('', { nonNullable: true, validators: [Validators.required] }));
  }

  protected open(p: Panel): void {
    const c = this.claim();
    this.panel.set(this.panel() === p ? 'none' : p);
    if (!c) return;
    if (p === 'assess') { this.reserve.setValue(c.reserveAmount ?? c.estimatedLoss); this.notes.setValue(c.assessmentNotes ?? ''); }
    if (p === 'approve') this.amount.setValue(c.reserveAmount ?? c.estimatedLoss);
  }

  // ---- actions ----
  protected pickUp(): void { this.run(this.api.assign(this.id()), 'Claim assigned to you.'); }
  protected sendQuestion(): void {
    this.run(this.api.requestInformation(this.id(), this.question.value), 'Request sent to the claimant.', () => this.question.reset());
  }
  protected assess(): void { this.run(this.api.assess(this.id(), this.reserve.value ?? 0, this.notes.value), 'Assessment saved. Reserve updated.'); }
  protected approve(): void { this.run(this.api.approve(this.id(), this.amount.value ?? 0), 'Claim approved. Ready for settlement.'); }
  protected reject(): void { this.run(this.api.reject(this.id(), this.reason.value), 'Claim rejected.', () => this.reason.reset()); }
  protected settle(): void { this.run(this.api.settle(this.id(), this.paymentRef.value), 'Payment recorded. Claim closed.', () => this.paymentRef.reset()); }
  protected respond(requestId: string): void {
    const ctl = this.answerControl(requestId);
    this.run(this.api.respond(this.id(), requestId, ctl.value), 'Thank you. Your answer has been sent to your claims officer.', () => ctl.reset());
  }

  private run(call: Observable<ClaimDetail>, success: string, after?: () => void): void {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    call.subscribe({
      next: c => {
        this.claim.set(c);
        this.lastLoaded.set(new Date());
        this.panel.set('none');
        this.notice.set(success);
        this.busy.set(false);
        after?.();
      },
      error: e => {
        this.error.set(errorMessage(e));
        this.busy.set(false);
        if (isConflict(e)) this.load(this.id());
      },
    });
  }

  private load(id: string): void {
    this.api.get(id).subscribe({
      next: c => { this.claim.set(c); this.lastLoaded.set(new Date()); },
      error: e => this.error.set(errorMessage(e)),
    });
  }
}
