/**
 * API contract types. These mirror the backend DTOs in backend/src/ClaimsPlatform.Application/Dtos.cs
 * and the analytics records in ClaimsPlatform.AnalyticsService/AnalyticsEndpoints.cs.
 *
 * The backend owns the contract (OpenAPI at /openapi/v1.json). Regenerate these with:
 *   npx openapi-typescript http://localhost:5080/openapi/v1.json -o src/app/core/api/schema.d.ts
 * Hand-written here so the app builds without a running backend.
 */

export type ClaimType = 'Motor' | 'Property';
export type Market = 'SG' | 'MY' | 'TH' | 'ID' | 'HK' | 'PH';
export type ClaimStatus =
  | 'Submitted' | 'UnderReview' | 'AwaitingInformation' | 'Assessed' | 'Approved' | 'Rejected' | 'Settled';
export type UserRole = 'Claimant' | 'ClaimsOfficer' | 'ClaimsManager';
export type Priority = 'Normal' | 'High';

export const MARKETS: Market[] = ['SG', 'MY', 'TH', 'ID', 'HK', 'PH'];
export const MARKET_CURRENCY: Record<Market, string> = {
  SG: 'SGD', MY: 'MYR', TH: 'THB', ID: 'IDR', HK: 'HKD', PH: 'PHP',
};
export const CLAIM_STATUSES: ClaimStatus[] =
  ['Submitted', 'UnderReview', 'AwaitingInformation', 'Assessed', 'Approved', 'Rejected', 'Settled'];

// ---------- Auth ----------
export interface UserDto {
  id: string; email: string; fullName: string; role: UserRole; market: Market | null; approvalLimit: number | null;
}
export interface AuthResponse { accessToken: string; expiresAt: string; user: UserDto; }
export interface LoginRequest { email: string; password: string; }
export interface RegisterRequest { email: string; password: string; fullName: string; phone: string | null; }

// ---------- Claims ----------
export interface SubmitClaimRequest {
  type: ClaimType; market: Market; policyNumber: string; incidentDate: string;
  incidentLocation: string; description: string; estimatedLoss: number;
}

export interface ClaimSummary {
  id: string; claimNumber: string; type: ClaimType; market: Market; status: ClaimStatus; priority: Priority;
  estimatedLoss: number; reserveAmount: number; currency: string; assignedOfficerId: string | null;
  submittedAt: string; slaDueAt: string; slaBreached: boolean; updatedAt: string;
}

export interface InformationRequest {
  id: string; question: string; requestedAt: string; response: string | null; respondedAt: string | null;
}
export interface TimelineEntry { eventType: string; note: string | null; occurredAt: string; }

export interface ClaimDetail {
  id: string; claimNumber: string; type: ClaimType; market: Market; currency: string; status: ClaimStatus;
  priority: Priority; policyNumber: string; incidentDate: string; incidentLocation: string; description: string;
  estimatedLoss: number; approvedAmount: number | null; settledAmount: number | null; decisionReason: string | null;
  paymentReference: string | null; submittedAt: string; decidedAt: string | null; settledAt: string | null;
  informationRequests: InformationRequest[]; timeline: TimelineEntry[];
  // staff-only (null for claimants)
  assignedOfficerId: string | null; reserveAmount: number | null; assessmentNotes: string | null;
  slaDueAt: string | null; version: number;
}

export interface PagedResult<T> { items: T[]; page: number; pageSize: number; total: number; }

export interface ClaimQuery {
  status?: ClaimStatus; market?: Market; unassigned?: boolean; mine?: boolean; page?: number; pageSize?: number;
}

// ---------- Workload ----------
export interface MyWorkload {
  openClaims: number; byStatus: Partial<Record<ClaimStatus, number>>; slaBreached: number; dueWithin24h: number;
  awaitingClaimant: number; readyForDecision: number; claims: ClaimSummary[];
}
export interface OfficerLoad {
  officerId: string; officerName: string; openClaims: number; slaBreached: number; highPriority: number;
  reserveByCurrency: Record<string, number>;
}
export interface TeamWorkload {
  market: Market; unassigned: number; unassignedHighPriority: number; oldestUnassignedSubmittedAt: string | null;
  officers: OfficerLoad[];
}

// ---------- Analytics ----------
export interface ExposureRow {
  market: Market; claimType: ClaimType; currency: string; openClaims: number; highPriority: number;
  totalReserve: number; approvedUnpaid: number; unassessedEstimate: number;
}
export interface ExposureReport { asOf: string; dataFreshAsOf: string | null; rows: ExposureRow[]; }
export interface AgeingBucket { market: Market; bucket: string; count: number; reserve: number; currency: string; }
export interface OfficerPerformance {
  officerId: string; decided: number; approved: number; rejected: number; approvalRate: number;
  avgHoursToDecision: number; slaMetRate: number; settledAmount: number; currency: string | null;
}

/** RFC 7807 body returned by the backend for every error. */
export interface ProblemDetails {
  type?: string; title?: string; status?: number; detail?: string; errors?: Record<string, string[]>;
}
