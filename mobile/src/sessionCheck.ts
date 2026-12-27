import type { CurrentUserResponse } from '@contracts';
import { ApiError, type ApiClient } from './api/client';

/** What the server says about the session; `unknown` without an answer from it. */
export type SessionState = { state: 'user'; user: CurrentUserResponse } | { state: 'ended' } | { state: 'unknown' };

/**
 * Asks the server who is signed in. Only its clear "no" counts as an ended session: no connection,
 * a server that is down, or a Wi-Fi sign-in page answering in its place say nothing about it.
 */
export async function checkSession(api: ApiClient): Promise<SessionState> {
  try {
    const user = await api.get<CurrentUserResponse>('/api/v1/users/me');
    return user?.id ? { state: 'user', user } : { state: 'unknown' };
  } catch (error) {
    return { state: error instanceof ApiError && error.status === 401 ? 'ended' : 'unknown' };
  }
}

/** The answer, or `unknown` when it takes longer than the app should wait before showing the kept chats. */
export function answerWithin(check: Promise<SessionState>, ms: number): Promise<SessionState> {
  return new Promise((resolve) => {
    const timer = setTimeout(() => resolve({ state: 'unknown' }), ms);
    void check.then((answer) => {
      clearTimeout(timer);
      resolve(answer);
    });
  });
}
