import { Routes } from '@angular/router';
import { authGuard, guestGuard, roleGuard } from './core/auth/auth.guards';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'login' },

  // Public
  { path: 'login', canActivate: [guestGuard], loadComponent: () => import('./features/auth/login.page').then(m => m.LoginPage) },
  { path: 'register', canActivate: [guestGuard], loadComponent: () => import('./features/auth/register.page').then(m => m.RegisterPage) },

  // Claimant
  { path: 'my-claims', canActivate: [roleGuard('Claimant')], loadComponent: () => import('./features/claimant/my-claims.page').then(m => m.MyClaimsPage) },
  { path: 'claims/new', canActivate: [roleGuard('Claimant')], loadComponent: () => import('./features/claimant/new-claim.page').then(m => m.NewClaimPage) },

  // Shared: claim detail renders claimant or staff view by role
  { path: 'claims/:id', canActivate: [authGuard], loadComponent: () => import('./features/claims/claim-detail.page').then(m => m.ClaimDetailPage) },

  // Staff
  { path: 'workload', canActivate: [roleGuard('ClaimsOfficer', 'ClaimsManager')], loadComponent: () => import('./features/staff/workload.page').then(m => m.WorkloadPage) },
  { path: 'queue', canActivate: [roleGuard('ClaimsOfficer', 'ClaimsManager')], loadComponent: () => import('./features/staff/queue.page').then(m => m.QueuePage) },
  { path: 'team', canActivate: [roleGuard('ClaimsOfficer', 'ClaimsManager')], loadComponent: () => import('./features/staff/team.page').then(m => m.TeamPage) },

  // Manager
  { path: 'exposure', canActivate: [roleGuard('ClaimsManager')], loadComponent: () => import('./features/manager/exposure.page').then(m => m.ExposurePage) },

  { path: '**', redirectTo: 'login' },
];
