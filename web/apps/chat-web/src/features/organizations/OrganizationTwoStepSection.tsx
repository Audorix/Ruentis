import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from '../../app/router';
import type { OrganizationMemberResponse, OrganizationResponse } from '../../shared/api/contracts';
import { ApiError } from '../../shared/api/httpClient';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from './organizationsApi';

/** Members get two weeks unless another day is chosen. */
const inTwoWeeks = () => new Date(Date.now() + 14 * 86_400_000).toISOString().slice(0, 10);

/** Requiring two-step sign-in from the members, from a day on (Phase 156). */
export function OrganizationTwoStepSection({ organization, members, onSaved }: {
  organization: OrganizationResponse; members: readonly OrganizationMemberResponse[]; onSaved: (organization: OrganizationResponse) => void;
}) {
  const { t } = useTranslation();
  const [required, setRequired] = useState(!!organization.twoStepFrom);
  const [from, setFrom] = useState(organization.twoStepFrom ?? inTwoWeeks());
  const [byProvider, setByProvider] = useState(organization.twoStepByProvider !== false);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const without = members.filter((m) => m.twoStep === 'off' || (m.twoStep === 'provider' && !byProvider)).length;

  const change = (action: () => void) => {
    setSaved(false);
    action();
  };
  const save = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    setSaved(false);
    try {
      onSaved(await api.requireTwoStep(organization.id, required ? { required, from, byProvider } : { required }));
      setSaved(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="cx-card" aria-labelledby="org-two-step-title">
      <h2 id="org-two-step-title" className="cx-card-title">{t('twoStepRule.org.title')}</h2>
      <p className="cx-muted">{t('twoStepRule.org.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {error instanceof ApiError && error.code === 'two_step_yourself_first' && <p><Link to="/account?tab=security">{t('twoStepRule.setUpAction')}</Link></p>}
      {saved && <FormAlert tone="success">{t('twoStepRule.org.saved')}</FormAlert>}
      <form onSubmit={(event) => void save(event)}>
        <div className="form-check form-switch mb-3">
          <input id="org-two-step" className="form-check-input" type="checkbox" role="switch" checked={required} onChange={(e) => change(() => setRequired(e.target.checked))} />
          <label className="form-check-label" htmlFor="org-two-step">{t('twoStepRule.org.required')}</label>
        </div>
        {required && (
          <>
            <div className="mb-3">
              <label className="form-label" htmlFor="org-two-step-from">{t('twoStepRule.org.from')}</label>
              <input id="org-two-step-from" className="form-control w-auto" type="date" required value={from} onChange={(e) => change(() => setFrom(e.target.value))} aria-describedby="org-two-step-from-hint" />
              <div id="org-two-step-from-hint" className="form-text">{t('twoStepRule.org.fromHint')}</div>
            </div>
            <div className="form-check mb-3">
              <input id="org-two-step-provider" className="form-check-input" type="checkbox" checked={byProvider} onChange={(e) => change(() => setByProvider(e.target.checked))} aria-describedby="org-two-step-provider-hint" />
              <label className="form-check-label" htmlFor="org-two-step-provider">{t('twoStepRule.org.byProvider')}</label>
              <div id="org-two-step-provider-hint" className="form-text">{t('twoStepRule.org.byProviderHint')}</div>
            </div>
            <p>{without > 0 ? t('twoStepRule.org.without', { count: without }) : t('twoStepRule.org.withoutNone')}</p>
          </>
        )}
        <button type="submit" className="btn btn-primary" disabled={busy || (required && !from)}>{t('account.save')}</button>
      </form>
    </section>
  );
}
