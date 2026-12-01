import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AgeingBucket, ClaimDetail, ClaimQuery, ClaimSummary, ExposureReport, Market, MyWorkload, OfficerPerformance,
  PagedResult, SubmitClaimRequest, TeamWorkload,
} from './models';

function toParams(q: object): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(q)) if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
  return p;
}

/** Claims API (Auth is in AuthService). One method per backend endpoint. */
@Injectable({ providedIn: 'root' })
export class ClaimsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiBaseUrl}/api/v1/claims`;

  // Claimant
  submit(req: SubmitClaimRequest): Observable<ClaimDetail> { return this.http.post<ClaimDetail>(this.base, req); }
  respond(id: string, requestId: string, response: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/information-requests/${requestId}/response`, { response });
  }

  // Shared (scoped by role on the server)
  list(q: ClaimQuery = {}): Observable<PagedResult<ClaimSummary>> {
    return this.http.get<PagedResult<ClaimSummary>>(this.base, { params: toParams(q) });
  }
  get(id: string): Observable<ClaimDetail> { return this.http.get<ClaimDetail>(`${this.base}/${id}`); }

  // Staff
  assign(id: string, officerId: string | null = null): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/assign`, { officerId });
  }
  requestInformation(id: string, question: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/information-requests`, { question });
  }
  assess(id: string, reserveAmount: number, notes: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/assessment`, { reserveAmount, notes });
  }
  approve(id: string, amount: number): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/approve`, { amount });
  }
  reject(id: string, reason: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/reject`, { reason });
  }
  settle(id: string, paymentReference: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${this.base}/${id}/settle`, { paymentReference });
  }
}

@Injectable({ providedIn: 'root' })
export class WorkloadApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiBaseUrl}/api/v1/workload`;

  mine(): Observable<MyWorkload> { return this.http.get<MyWorkload>(`${this.base}/me`); }
  team(market?: Market): Observable<TeamWorkload> {
    return this.http.get<TeamWorkload>(`${this.base}/team`, { params: toParams({ market }) });
  }
}

/** Analytics service (separate deployable, eventually consistent). */
@Injectable({ providedIn: 'root' })
export class AnalyticsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.analyticsBaseUrl}/api/v1/analytics`;

  exposure(market?: Market): Observable<ExposureReport> {
    return this.http.get<ExposureReport>(`${this.base}/exposure`, { params: toParams({ market }) });
  }
  ageing(market?: Market): Observable<AgeingBucket[]> {
    return this.http.get<AgeingBucket[]>(`${this.base}/ageing`, { params: toParams({ market }) });
  }
  performance(market?: Market, days = 30): Observable<OfficerPerformance[]> {
    return this.http.get<OfficerPerformance[]>(`${this.base}/performance`, { params: toParams({ market, days }) });
  }
}
