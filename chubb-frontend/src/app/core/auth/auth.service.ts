import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthResponse, LoginRequest, RegisterRequest, UserDto, UserRole } from '../api/models';

const STORAGE_KEY = 'claims.session';

interface Session { token: string; expiresAt: string; user: UserDto; }

/**
 * Holds the JWT and current user as signals.
 * The token sits in sessionStorage (cleared when the tab closes). For production, an IdP with
 * httpOnly cookies / PKCE is the next step (see backend README).
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly base = `${environment.apiBaseUrl}/api/v1/auth`;

  private readonly session = signal<Session | null>(this.restore());

  readonly user = computed(() => this.session()?.user ?? null);
  readonly token = computed(() => this.session()?.token ?? null);
  readonly isLoggedIn = computed(() => this.session() !== null);
  readonly role = computed(() => this.user()?.role ?? null);
  readonly isClaimant = computed(() => this.role() === 'Claimant');
  readonly isStaff = computed(() => this.role() === 'ClaimsOfficer' || this.role() === 'ClaimsManager');
  readonly isManager = computed(() => this.role() === 'ClaimsManager');

  login(req: LoginRequest): Observable<AuthResponse> {
    return this.http.post<AuthResponse>(`${this.base}/login`, req).pipe(tap(r => this.store(r)));
  }

  register(req: RegisterRequest): Observable<AuthResponse> {
    return this.http.post<AuthResponse>(`${this.base}/register`, req).pipe(tap(r => this.store(r)));
  }

  logout(redirect = true): void {
    sessionStorage.removeItem(STORAGE_KEY);
    this.session.set(null);
    if (redirect) void this.router.navigate(['/login']);
  }

  hasRole(...roles: UserRole[]): boolean {
    const r = this.role();
    return r !== null && roles.includes(r);
  }

  /** Where each audience lands after sign-in. */
  homeRoute(): string {
    switch (this.role()) {
      case 'Claimant': return '/my-claims';
      case 'ClaimsManager': return '/team';
      case 'ClaimsOfficer': return '/workload';
      default: return '/login';
    }
  }

  private store(r: AuthResponse): void {
    const s: Session = { token: r.accessToken, expiresAt: r.expiresAt, user: r.user };
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify(s));
    this.session.set(s);
  }

  private restore(): Session | null {
    try {
      const raw = sessionStorage.getItem(STORAGE_KEY);
      if (!raw) return null;
      const s = JSON.parse(raw) as Session;
      return new Date(s.expiresAt).getTime() > Date.now() ? s : null;
    } catch {
      return null;
    }
  }
}
