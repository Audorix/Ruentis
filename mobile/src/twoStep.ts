import { ApiError } from './api/client';

/**
 * What the sign-in screen does after a failed attempt (Phase 155): ask for the code, stay there to
 * try another one, or start again with the password.
 */
export function afterFailure(error: unknown, askedForCode: boolean): { step: 'password' | 'code'; error: unknown } {
  const code = error instanceof ApiError ? error.code : undefined;
  if (code === 'two_step_required') return { step: 'code', error: null };
  if (!askedForCode) return { step: 'password', error };
  if (code === 'two_step_locked' || code === 'invalid_credentials') {
    // The password was right a moment ago: the account is locked for a while.
    return { step: 'password', error: new ApiError('http', { status: 401, code: 'two_step_locked' }) };
  }
  return { step: 'code', error };
}
