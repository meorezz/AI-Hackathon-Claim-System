import { HttpErrorResponse } from '@angular/common/http';
import { ProblemDetails } from './models';

/** Turns the backend's ProblemDetails into one readable message for the UI. */
export function errorMessage(err: unknown): string {
  if (!(err instanceof HttpErrorResponse)) return 'Something went wrong. Please try again.';
  if (err.status === 0) return 'Cannot reach the server. Check that the API is running.';

  const p = (err.error ?? {}) as ProblemDetails;
  if (p.errors) {
    const first = Object.values(p.errors).flat()[0];
    if (first) return first;
  }
  if (p.title) return p.detail ? `${p.title} ${p.detail}` : p.title;

  // A 5xx with no ProblemDetails body did not come from our API: in dev it is the proxy failing to reach it.
  if (err.status >= 500 && !p.title) {
    return 'The API did not respond. Check the "Claims API :5080" window is running and open http://localhost:5080/health.';
  }

  switch (err.status) {
    case 401: return 'Your session has expired. Please sign in again.';
    case 403: return 'You are not allowed to do that.';
    case 404: return 'Not found.';
    case 409: return 'This claim was changed by someone else. Reloaded the latest version.';
    default: return `Request failed (${err.status}).`;
  }
}

export const isConflict = (err: unknown) => err instanceof HttpErrorResponse && err.status === 409;
