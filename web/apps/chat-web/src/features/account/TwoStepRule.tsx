import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, navigate } from '../../app/router';
import type { TwoStepRuleResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { formatDay } from '../../shared/format';
import { useAuth } from '../auth/AuthContext';
import { errorMessage } from '../auth/errors';
import { removeMember } from '../organizations/organizationsApi';
import { PasskeySection } from './PasskeySection';
import { TwoStepSection } from './TwoStepSection';

const listNames = (names: string[], language: string) => new Intl.ListFormat(language, { type: 'conjunction' }).format(names);

/**
 * Two-step sign-in is required (Phase 156) and this session does not have it: what to do, instead of
 * the app (`scope` "app") or the administration.
 */
export function TwoStepRuleGate({ scope }: { scope: 'app' | 'administration' }) {
  const { t, i18n } = useTranslation();
  const { user, refreshUser, signOut } = useAuth();
  const [error, setError] = useState<unknown>(null);
  const [confirm, confirmDialog] = useConfirm();
  const rule = user?.twoStepRule;
  if (!user || !rule) return null;

  const leaveTo = (address: string) => void signOut().then(() => navigate(address, { replace: true }));
  const here = window.location.pathname === '/sign-in' ? '/' : window.location.pathname + window.location.search;
  const due = scope === 'app' ? rule.organizations.filter((o) => o.due) : [];
  const leave = async (organization: { id: string; name: string }) => {
    if (!(await confirm({
      title: t('confirm.leaveOrganization.title', { name: organization.name }),
      text: t('confirm.leaveOrganization.text'),
      confirmLabel: t('confirm.leaveOrganization.action'),
    }))) return;
    setError(null);
    try {
      await removeMember(organization.id, user.id);
      await refreshUser();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="cx-two-step-gate">
      {confirmDialog}
      <section className="cx-card" aria-labelledby="two-step-gate-title">
        <h1 id="two-step-gate-title" className="cx-card-title">{t('twoStepRule.title')}</h1>
        <p>{scope === 'app' ? t('twoStepRule.byOrganization', { count: due.length, names: listNames(due.map((o) => o.name), i18n.language) }) : t('twoStepRule.byInstallation')}</p>
        <p className="mb-0">{t(`twoStepRule.${rule.action}`)}</p>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {rule.action !== 'setUp' && (
          <button type="button" className="btn btn-primary mt-3" onClick={() => leaveTo(rule.action === 'signInAgain' ? `/sign-in?returnUrl=${encodeURIComponent(here)}` : '/forgot-password')}>
            {t(rule.action === 'signInAgain' ? 'twoStepRule.signInAgainAction' : 'twoStepRule.addPasswordAction')}
          </button>
        )}
      </section>
      {rule.action === 'setUp' && <TwoStepSection onChanged={refreshUser} />}
      {rule.action === 'setUp' && <PasskeySection onChanged={refreshUser} />}
      {scope === 'app' && (
        <div className="d-flex flex-wrap gap-2">
          <button type="button" className="btn btn-outline-secondary" onClick={() => leaveTo('/')}>{t('nav.signOut')}</button>
          {due.map((o) => (
            <button key={o.id} type="button" className="btn btn-link" onClick={() => void leave(o)}>{t('twoStepRule.leave', { name: o.name })}</button>
          ))}
        </div>
      )}
    </div>
  );
}

/** Before the day: who will require it, and from when. "Later" hides it until the page is loaded again. */
export function TwoStepRuleNotice({ rule }: { rule: TwoStepRuleResponse }) {
  const { t, i18n } = useTranslation();
  const [hidden, setHidden] = useState(false);
  const organizations = rule.organizations.filter((o) => !o.due);
  const administrators = rule.forAdministrators && !rule.administrationBlocked;
  if (hidden || (organizations.length === 0 && !administrators)) return null;
  const from = organizations.map((o) => o.from).sort()[0] ?? rule.from;
  return (
    <aside className="cx-two-step-notice" aria-label={t('twoStepRule.title')}>
      <NavIcon name="shield" size={20} />
      <p className="mb-0">
        {organizations.length > 0
          ? t('twoStepRule.organizationFrom', { count: organizations.length, date: formatDay(from, i18n.language), names: listNames(organizations.map((o) => o.name), i18n.language) })
          : t('twoStepRule.installationFrom', { date: formatDay(from, i18n.language) })}
      </p>
      <Link to="/account?tab=security" className="btn btn-sm btn-primary">{t(rule.action === 'setUp' ? 'twoStepRule.setUpAction' : 'twoStepRule.look')}</Link>
      <button type="button" className="btn btn-sm btn-link" onClick={() => setHidden(true)}>{t('twoStepRule.later')}</button>
    </aside>
  );
}
