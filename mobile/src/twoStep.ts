import type { TwoStepRuleResponse } from '@contracts';
import { ApiError } from './api/client';
import { language, namesInWords, shortDate, twoStepRuleText, type Language } from './i18n';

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

/** An organization requires two-step sign-in and it is not there (Phase 156): who asks, and what to do. */
export function heldBackText(rule: TwoStepRuleResponse, lang: Language = language): { title: string; who: string; what: string } {
  const names = rule.organizations.filter((o) => o.due).map((o) => o.name);
  return {
    title: twoStepRuleText('title', {}, lang),
    who: twoStepRuleText(names.length === 1 ? 'byOrganization_one' : 'byOrganization_other', { names: namesInWords(names, lang) }, lang),
    what: twoStepRuleText(rule.action, {}, lang),
  };
}

/** Before the day; null when nothing is coming. The rule for administrators matters on the web only. */
export function noticeText(rule: TwoStepRuleResponse, lang: Language = language): string | null {
  const coming = rule.organizations.filter((o) => !o.due);
  if (coming.length === 0) return null;
  const from = coming.map((o) => o.from).sort()[0]!;
  const names = namesInWords(coming.map((o) => o.name), lang);
  return twoStepRuleText(coming.length === 1 ? 'organizationFrom_one' : 'organizationFrom_other', { date: shortDate(from, lang), names }, lang);
}
