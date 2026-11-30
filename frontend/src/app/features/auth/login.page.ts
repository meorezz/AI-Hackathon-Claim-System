import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { errorMessage } from '../../core/api/api-error';
import { AuthService } from '../../core/auth/auth.service';
import { Alert } from '../../shared/alert';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, Alert],
  template: `
    <section class="auth-card card">
      <h1>Sign in</h1>
      <p class="muted">Claimants and claims staff use the same app.</p>
      <app-alert [message]="error()" />
      <form [formGroup]="form" (ngSubmit)="submit()">
        <label>Email <input type="email" formControlName="email" autocomplete="username" /></label>
        <label>Password <input type="password" formControlName="password" autocomplete="current-password" /></label>
        <button class="primary" type="submit" [disabled]="form.invalid || busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
      </form>
      <p class="muted">New claimant? <a routerLink="/register">Create an account</a></p>

      <details class="demo">
        <summary>Demo accounts (development seed)</summary>
        @for (d of demo; track d.email) {
          <button class="link" type="button" (click)="fill(d.email)">{{ d.label }} — {{ d.email }}</button>
        }
        <p class="muted small">Password for all: Passw0rd!</p>
      </details>
    </section>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected readonly demo = [
    { label: 'Claimant', email: 'claimant@example.com' },
    { label: 'Officer (MY)', email: 'officer1.my@insurer.test' },
    { label: 'Manager (MY)', email: 'manager.my@insurer.test' },
  ];

  protected fill(email: string): void {
    this.form.setValue({ email, password: 'Passw0rd!' });
  }

  protected submit(): void {
    this.busy.set(true);
    this.error.set(null);
    this.auth.login(this.form.getRawValue()).subscribe({
      next: () => void this.router.navigateByUrl(this.auth.homeRoute()),
      error: e => {
        this.error.set(e?.status === 401 ? 'Email or password is incorrect.' : errorMessage(e));
        this.busy.set(false);
      },
    });
  }
}
