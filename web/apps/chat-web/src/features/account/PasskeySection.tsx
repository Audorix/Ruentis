import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { PasskeyResponse, TwoStepStateResponse } from '../../shared/api/contracts';
import { ApiError } from '../../shared/api/httpClient';
import { Field, FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import * as api from '../auth/authApi';
import { useAuth } from '../auth/AuthContext';
import { fieldErrors } from '../auth/errors';
import { addPasskey, listPasskeys, passkeyMessage, passkeysWork, removePasskey, renamePasskey } from '../auth/passkeys';

type Step = { name: 'closed' } | { name: 'add' } | { name: 'rename'; key: PasskeyResponse } | { name: 'remove'; key: PasskeyResponse };

const nameMaxLength = 60;

/**
 * Passkeys and security keys (Phase 158). Adding and removing need the password, and a code with
 * two-step sign-in. `onChanged`: one was added or removed, which may open or close a two-step rule.
 */
export function PasskeySection({ onChanged }: { onChanged?: () => Promise<void> | void } = {}) {
  const { t, i18n } = useTranslation();
  const { config } = useAuth();
  const [keys, setKeys] = useState<PasskeyResponse[] | null>(null);
  const [twoStep, setTwoStep] = useState<TwoStepStateResponse | null>(null);
  const [step, setStep] = useState<Step>({ name: 'closed' });
  const [name, setName] = useState('');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);

  const load = () => Promise.all([listPasskeys().then(setKeys), api.getTwoStep().then(setTwoStep)]).then(() => undefined, setError);
  useEffect(() => {
    void load();
  }, []);

  const go = (next: Step, message: string | null = null) => {
    setStep(next);
    setName(next.name === 'rename' ? next.key.name : '');
    setPassword('');
    setCode('');
    setError(null);
    setNotice(message);
    // Two-step sign-in may have been switched on or off in the card beside this one.
    if (next.name === 'add' || next.name === 'remove') void api.getTwoStep().then(setTwoStep, setError);
  };
  const run = async (event: FormEvent, action: () => Promise<string>) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const done = await action();
      await load();
      go({ name: 'closed' }, done);
      heading.current?.focus();
    } catch (err) {
      setError(err);
      setCode('');
    } finally {
      setBusy(false);
    }
  };

  // Browsers offer no passkeys at this server's address, and there never were any.
  if (!config?.passkeyDomain && !keys?.length) return null;

  const works = passkeysWork(config);
  const date = new Intl.DateTimeFormat(i18n.resolvedLanguage ?? 'en', { dateStyle: 'medium' });
  const isValidation = error instanceof ApiError && error.code === 'validation_failed';
  const secondCode = twoStep?.enabled === true;
  const cancel = <button type="button" className="btn btn-outline-secondary" onClick={() => go({ name: 'closed' })}>{t('account.twoStep.cancel')}</button>;
  const nameField = (hint?: string) => (
    <Field label={t('passkeys.name')} hint={hint} maxLength={nameMaxLength} autoComplete="off" value={name} onChange={(e) => setName(e.target.value)} errors={fieldErrors(error, 'name', t)} />
  );
  const proof = (
    <>
      <Field label={t('auth.fields.currentPassword')} type="password" autoComplete="current-password" value={password}
        onChange={(e) => setPassword(e.target.value)} errors={fieldErrors(error, 'password', t)} />
      {secondCode && (
        <Field label={t('auth.twoStep.codeOrRecovery')} autoComplete="one-time-code" autoCapitalize="characters" spellCheck={false} maxLength={20}
          value={code} onChange={(e) => setCode(e.target.value)} errors={fieldErrors(error, 'code', t)} />
      )}
    </>
  );
  const proven = !!password && (!secondCode || !!code.trim());

  return (
    <section className="cx-card" aria-labelledby="passkeys-title">
      <div className="cx-card-header">
        <h2 id="passkeys-title" className="cx-card-title" ref={heading} tabIndex={-1}>{t('passkeys.title')}</h2>
      </div>
      {notice && <FormAlert tone="success">{notice}</FormAlert>}
      {error !== null && !isValidation && <FormAlert tone="danger">{passkeyMessage(error, t)}</FormAlert>}

      {step.name === 'closed' && keys && twoStep && (
        <>
          <p className="cx-muted">{t(twoStep.available ? 'passkeys.summary' : 'passkeys.providerOnly')}</p>
          {keys.length > 0 && (
            <ul className="list-unstyled cx-session-list" aria-label={t('passkeys.title')}>
              {keys.map((key) => (
                <li key={key.id} className="cx-session">
                  <span className="cx-session-icon" aria-hidden="true"><NavIcon name="shield" size={20} /></span>
                  <div className="flex-grow-1 min-w-0">
                    <strong>{key.name}</strong>
                    <div className="cx-meta">{t(key.synced ? 'passkeys.addedSynced' : 'passkeys.added', { date: date.format(new Date(key.createdAtUtc)) })}</div>
                  </div>
                  <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => go({ name: 'rename', key })}
                    aria-label={t('passkeys.renameNamed', { name: key.name })}>{t('passkeys.rename')}</button>
                  <button type="button" className="btn btn-sm btn-outline-danger" onClick={() => go({ name: 'remove', key })}
                    aria-label={t('passkeys.removeNamed', { name: key.name })}>{t('passkeys.remove')}</button>
                </li>
              ))}
            </ul>
          )}
          {keys.length > 0 && !twoStep.enabled && <p className="cx-muted">{t('passkeys.passwordStillWorks')}</p>}
          {twoStep.available && (works
            ? <button type="button" className="btn btn-primary" onClick={() => go({ name: 'add' })}>{t('passkeys.add')}</button>
            : <p className="cx-muted mb-0">{t('passkeys.notHere', { address: config?.passkeyDomain ?? '' })}</p>)}
        </>
      )}

      {step.name === 'add' && (
        <form noValidate onSubmit={(e) => void run(e, async () => {
          const added = await addPasskey(password, secondCode ? code : undefined, name);
          await onChanged?.();
          return t('passkeys.addedNotice', { name: added.name });
        })}>
          <p className="cx-muted">{t('passkeys.addHint')}</p>
          {nameField(t('passkeys.nameHint'))}
          {proof}
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !proven}>{t('account.twoStep.next')}</button>
            {cancel}
          </div>
        </form>
      )}

      {step.name === 'rename' && (
        <form noValidate onSubmit={(e) => void run(e, async () => {
          await renamePasskey(step.key.id, name);
          return t('account.saved');
        })}>
          {nameField()}
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !name.trim()}>{t('passkeys.save')}</button>
            {cancel}
          </div>
        </form>
      )}

      {step.name === 'remove' && (
        <form noValidate onSubmit={(e) => void run(e, async () => {
          await removePasskey(step.key.id, password, secondCode ? code : undefined);
          await onChanged?.();
          return t('passkeys.removedNotice', { name: step.key.name });
        })}>
          <h3 className="h6">{t('passkeys.removeTitle', { name: step.key.name })}</h3>
          <p className="cx-muted">{t('passkeys.removeHint')}</p>
          {proof}
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-danger" disabled={busy || !proven}>{t('passkeys.remove')}</button>
            {cancel}
          </div>
        </form>
      )}
    </section>
  );
}
