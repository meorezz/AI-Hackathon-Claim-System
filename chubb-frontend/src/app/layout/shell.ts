import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';

/** One app, two audiences: the nav shows only what the signed-in role can use. */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="topbar">
      <a class="brand" [routerLink]="auth.homeRoute()">CHUBB<span>Claims</span></a>
      @if (auth.user(); as u) {
        <nav>
          @if (auth.isClaimant()) {
            <a routerLink="/my-claims" routerLinkActive="active">My claims</a>
            <a routerLink="/claims/new" routerLinkActive="active">Report an incident</a>
          }
          @if (auth.isStaff()) {
            <a routerLink="/workload" routerLinkActive="active">My workload</a>
            <a routerLink="/queue" routerLinkActive="active">Queue</a>
            <a routerLink="/team" routerLinkActive="active">Team</a>
          }
          @if (auth.isManager()) {
            <a routerLink="/exposure" routerLinkActive="active">Exposure</a>
          }
        </nav>
        <div class="who">
          <span>{{ u.fullName }}@if (u.market) { · {{ u.market }} }</span>
          <button class="link" (click)="auth.logout()">Sign out</button>
        </div>
      }
    </header>
    <main class="page"><router-outlet /></main>
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);
}
