import { useState } from 'react';
import { useTranslation } from 'react-i18next';

/**
 * Phase 129: nobody is told by email about an invitation, so whoever invites sends this link. It leads to the
 * invitations of the person who opens it and is no secret: it works only for somebody signed in with the invited address.
 */
export function CopyInvitationLink({ page }: { page: 'organizations' | 'channels' }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState<boolean | null>(null);
  const copy = () =>
    void (navigator.clipboard?.writeText(`${window.location.origin}/${page}?show=invitations`) ?? Promise.reject()).then(() => setCopied(true), () => setCopied(false));
  return (
    <div className="mt-2">
      <p className="cx-muted mb-1">{t('organizations.invitationLinkHint')}</p>
      <button type="button" className="btn btn-sm btn-outline-secondary" onClick={copy}>{t('organizations.copyInvitationLink')}</button>{' '}
      <span role="status">{copied !== null && t(copied ? 'tools.linkCopied' : 'tools.linkNotCopied')}</span>
    </div>
  );
}
