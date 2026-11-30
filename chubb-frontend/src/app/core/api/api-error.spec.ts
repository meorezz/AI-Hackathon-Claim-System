import { HttpErrorResponse } from '@angular/common/http';
import { errorMessage, isConflict } from './api-error';

describe('errorMessage', () => {
  it('uses the first validation error from ProblemDetails', () => {
    const err = new HttpErrorResponse({ status: 400, error: { title: 'Validation', errors: { EstimatedLoss: ['Must be > 0'] } } });
    expect(errorMessage(err)).toBe('Must be > 0');
  });

  it('uses the problem title for business-rule errors', () => {
    const err = new HttpErrorResponse({ status: 422, error: { title: 'Action not allowed while claim is Approved.' } });
    expect(errorMessage(err)).toBe('Action not allowed while claim is Approved.');
  });

  it('explains an unreachable server', () => {
    expect(errorMessage(new HttpErrorResponse({ status: 0 }))).toContain('Cannot reach the server');
  });

  it('detects concurrency conflicts', () => {
    expect(isConflict(new HttpErrorResponse({ status: 409 }))).toBe(true);
  });
});
