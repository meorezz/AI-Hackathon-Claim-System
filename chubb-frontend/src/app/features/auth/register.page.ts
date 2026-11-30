import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { errorMessage } from '../../core/api/api-error';
import { AuthService } from '../../core/auth/auth.service';
import { Alert } from '../../shared/alert';

@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, Alert],
  template: `
    <section class="auth-card card">
      <h1>Create your account</h1>
      <p class="muted">Register to report and track your claims online.</p>
      <app-alert [message]="error()" />
      <form [formGroup]="form" (ngSubmit)="submit()">
        <label>Full name <input formControlName="fullName" autocomplete="name" /></label>
        <label>Email <input type="email" formControlName="email" autocomplete="email" /></label>
        <label>Mobile (optional, for SMS updates) <input formControlName="phone" autocomplete="tel" /></label>
        <label>Password (min 8 characters) <input type="password" formControlName="password" autocomplete="new-password" /></label>
        <button class="primary" type="submit" [disabled]="form.invalid || busy()">Create account</button>
      </form>
      <p class="muted">Already registered? <a routerLink="/login">Sign in</a></p>
    </section>
  `,
})
export class RegisterPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    fullName: ['', Validators.required],
    email: ['', [Validators.required, Validators.email]],
    phone: [''],
    password: ['', [Validators.required, Validators.minLength(8)]],
  });

  protected submit(): void {
    const v = this.form.getRawValue();
    this.busy.set(true);
    this.error.set(null);
    this.auth.register({ ...v, phone: v.phone || null }).subscribe({
      next: () => void this.router.navigateByUrl('/my-claims'),
      error: e => { this.error.set(errorMessage(e)); this.busy.set(false); },
    });
  }
}
