import { ClaimStatus } from '../core/api/models';

/** Claimant-friendly wording. Internal status names never reach the claimant UI. */
export const STATUS_LABEL: Record<ClaimStatus, string> = {
  Submitted: 'Received',
  UnderReview: 'Under review',
  AwaitingInformation: 'Information needed',
  Assessed: 'Assessed',
  Approved: 'Approved',
  Rejected: 'Declined',
  Settled: 'Paid',
};

export const STAFF_STATUS_LABEL: Record<ClaimStatus, string> = {
  Submitted: 'Unassigned',
  UnderReview: 'Under review',
  AwaitingInformation: 'Awaiting claimant',
  Assessed: 'Ready for decision',
  Approved: 'Approved – to settle',
  Rejected: 'Rejected',
  Settled: 'Settled',
};

export const EVENT_LABEL: Record<string, string> = {
  ClaimSubmitted: 'Claim reported',
  ClaimAssigned: 'Officer assigned',
  InformationRequested: 'Information requested',
  InformationProvided: 'Information provided',
  ClaimAssessed: 'Assessed',
  ClaimApproved: 'Approved',
  ClaimRejected: 'Rejected',
  ClaimSettled: 'Paid',
};

/** Claimant progress steps (the five a customer cares about). */
export const CLAIMANT_STEPS: { label: string; reachedBy: ClaimStatus[] }[] = [
  { label: 'Received', reachedBy: ['Submitted', 'UnderReview', 'AwaitingInformation', 'Assessed', 'Approved', 'Rejected', 'Settled'] },
  { label: 'Under review', reachedBy: ['UnderReview', 'AwaitingInformation', 'Assessed', 'Approved', 'Rejected', 'Settled'] },
  { label: 'Decision', reachedBy: ['Approved', 'Rejected', 'Settled'] },
  { label: 'Paid', reachedBy: ['Settled'] },
];
