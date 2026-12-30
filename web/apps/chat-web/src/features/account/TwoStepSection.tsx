import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { renderSVG } from 'uqr';
import type { RememberedDeviceResponse, TwoStepSetupResponse, TwoStepStateResponse } from '../../shared/api/contracts';
import { ApiError } from '../../shared/api/httpClient';
import { Field, FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import * as api from '../auth/authApi';
import { fieldErrors } from '../auth/errors';
import { passkeyMessage } from '../auth/passkeys';
import { useAuth } from '../auth/AuthContext';

type Step =
  | { name: 'closed' }
  | { name: 'password' }
  | { name: 'scan'; setup: TwoStepSetupResponse }
  | { name: 'codes'; codes: string[] }
  | { name: 'confirm'; action: 'newCodes' | 'turnOff' };

/**
 * Two-step sign-in (Phase 155): switched on with a QR code after confirming the password. The
 * recovery codes are shown once. New codes and switching off need the password and a code.
 * `onChanged`: it was switched on and the recovery codes were seen, or it was switched off.
 */
export function TwoStepSection({ onChanged }: { onChanged?: () => Promise<void> | void } = {}) {
  const { t } = useTranslation();
  const { config } = useAuth();
  const [state, setState] = useState<TwoStepStateResponse | null>(null);
  const [step, setStep] = useState<Step>({ name: 'closed' });
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);

  const load = () => api.getTwoStep().then(setState, setError);
  useEffect(() => {
    void load();
  }, []);

  const go = (next: Step, message: string | null = null) => {
    setStep(next);
    setPassword('');
    setCode('');
    setError(null);
    setNotice(message);
  };
  const run = async (event: FormEvent, action: () => Promise<void>) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (err) {
      // The time for this setup is over: a new QR code is needed.
      if (err instanceof ApiError && err.code === 'two_step_setup_expired') go({ name: 'password' });
      setError(err);
      setCode('');
    } finally {
      setBusy(false);
    }
  };

  const showCodes = async (codes: string[]) => {
    go({ name: 'codes', codes });
    heading.current?.focus();
    await load();
  };

  const passwordField = (
    <Field label={t('auth.fields.currentPassword')} type="password" autoComplete="current-password" value={password}
      onChange={(e) => setPassword(e.target.value)} errors={fieldErrors(error, 'password', t)} />
  );
  const cancel = <button type="button" className="btn btn-outline-secondary" onClick={() => go({ name: 'closed' })}>{t('account.twoStep.cancel')}</button>;
  const isValidation = error instanceof ApiError && error.code === 'validation_failed';

  return (
    <section className="cx-card" aria-labelledby="two-step-title">
      <div className="cx-card-header">
        <h2 id="two-step-title" className="cx-card-title" ref={heading} tabIndex={-1}>{t('account.twoStep.title')}</h2>
        {state?.available && (
          <span className={`badge ${state.enabled ? 'text-bg-success' : 'text-bg-secondary'}`}>{t(state.enabled ? 'account.twoStep.on' : 'account.twoStep.off')}</span>
        )}
      </div>
      {notice && <FormAlert tone="success">{notice}</FormAlert>}
      {error !== null && !isValidation && <FormAlert tone="danger">{passkeyMessage(error, t)}</FormAlert>}
      {state && !state.available && <p className="cx-muted mb-0">{t('account.twoStep.providerOnly')}</p>}

      {step.name === 'closed' && state?.available && !state.enabled && (
        <>
          <p className="cx-muted">{t('account.twoStep.summary')}</p>
          <button type="button" className="btn btn-primary" onClick={() => go({ name: 'password' })}>{t('account.twoStep.turnOn')}</button>
        </>
      )}

      {step.name === 'closed' && state?.enabled && (
        <>
          <p className="cx-muted">{t('account.twoStep.summaryOn')}</p>
          <p className={state.recoveryCodesLeft < 3 ? 'text-danger' : undefined}>{t('account.twoStep.codesLeft', { count: state.recoveryCodesLeft })}</p>
          <div className="d-flex flex-wrap gap-2">
            <button type="button" className="btn btn-outline-secondary" onClick={() => go({ name: 'confirm', action: 'newCodes' })}>{t('account.twoStep.newCodes')}</button>
            <button type="button" className="btn btn-outline-danger" onClick={() => go({ name: 'confirm', action: 'turnOff' })}>{t('account.twoStep.turnOff')}</button>
          </div>
          {(config?.rememberedDeviceDays ?? 0) > 0 && <RememberedDevices />}
        </>
      )}

      {step.name === 'password' && (
        <form noValidate onSubmit={(e) => void run(e, async () => go({ name: 'scan', setup: await api.beginTwoStep(password) }))}>
          <p className="cx-muted">{t('account.twoStep.needApp')}</p>
          {passwordField}
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !password}>{t('account.twoStep.next')}</button>
            {cancel}
          </div>
        </form>
      )}

      {step.name === 'scan' && (
        <form noValidate onSubmit={(e) => void run(e, async () => showCodes(await api.enableTwoStep(step.setup.ticket, code)))}>
          <p>{t('account.twoStep.scan')}</p>
          <QrCode text={step.setup.address} label={t('account.twoStep.qrLabel')} />
          <p className="mt-3 mb-1">{t('account.twoStep.orKey')}</p>
          <p><code className="cx-two-step-key">{step.setup.key.match(/.{1,4}/g)!.join(' ')}</code></p>
          <p><a href={step.setup.address}>{t('account.twoStep.openApp')}</a></p>
          <CodeField label={t('auth.twoStep.code')} hint={t('account.twoStep.enableHint')} value={code} onChange={setCode} errors={fieldErrors(error, 'code', t)} />
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !code.trim()}>{t('account.twoStep.turnOn')}</button>
            {cancel}
          </div>
        </form>
      )}

      {step.name === 'codes' && <RecoveryCodes codes={step.codes} onDone={() => {
        go({ name: 'closed' }, t('account.twoStep.done'));
        void onChanged?.();
      }} />}

      {step.name === 'confirm' && (
        <form noValidate onSubmit={(e) => void run(e, async () => {
          if (step.action === 'newCodes') {
            await showCodes(await api.replaceRecoveryCodes(password, code));
          } else {
            await api.disableTwoStep(password, code);
            await load();
            go({ name: 'closed' }, t('account.twoStep.turnedOff'));
            await onChanged?.();
          }
        })}>
          <p className="cx-muted">{t(step.action === 'newCodes' ? 'account.twoStep.newCodesHint' : 'account.twoStep.turnOffHint')}</p>
          {passwordField}
          <CodeField label={t('auth.twoStep.codeOrRecovery')} value={code} onChange={setCode} errors={fieldErrors(error, 'code', t)} />
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className={`btn ${step.action === 'newCodes' ? 'btn-primary' : 'btn-danger'}`} disabled={busy || !password || !code.trim()}>
              {t(step.action === 'newCodes' ? 'account.twoStep.newCodes' : 'account.twoStep.turnOff')}
            </button>
            {cancel}
          </div>
        </form>
      )}
    </section>
  );
}

/** Devices that skip the code for a while (Phase 157). */
function RememberedDevices() {
  const { t, i18n } = useTranslation();
  const [devices, setDevices] = useState<RememberedDeviceResponse[] | null>(null);
  const [error, setError] = useState<unknown>(null);
  const load = () => api.listRememberedDevices().then(setDevices, setError);
  useEffect(() => {
    void load();
  }, []);
  const forget = async (id?: string) => {
    setError(null);
    try {
      await api.forgetDevice(id);
    } catch (err) {
      setError(err);
    }
    await load();
  };
  const date = new Intl.DateTimeFormat(i18n.resolvedLanguage ?? 'en', { dateStyle: 'medium' });
  return (
    <div className="mt-4">
      <h3 className="h6">{t('account.twoStep.devices.title')}</h3>
      {error !== null && <FormAlert tone="danger">{passkeyMessage(error, t)}</FormAlert>}
      {devices && <p className="cx-muted">{t(devices.length > 0 ? 'account.twoStep.devices.hint' : 'account.twoStep.devices.none')}</p>}
      {devices && devices.length > 0 && (
        <>
          <ul className="list-unstyled cx-session-list" aria-label={t('account.twoStep.devices.title')}>
            {devices.map((device) => (
              <li key={device.id} className="cx-session">
                <span className="cx-session-icon" aria-hidden="true"><NavIcon name="browser" size={20} /></span>
                <div className="flex-grow-1 min-w-0">
                  <strong>{device.description}</strong>
                  {device.current && <span className="badge text-bg-primary ms-2">{t('account.sessions.current')}</span>}
                  <div className="cx-meta">{t('account.twoStep.devices.until', { date: date.format(new Date(device.untilUtc)) })}</div>
                </div>
                <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => void forget(device.id)}
                  aria-label={t('account.twoStep.devices.forgetNamed', { name: device.description })}>
                  {t('account.twoStep.devices.forget')}
                </button>
              </li>
            ))}
          </ul>
          {devices.length > 1 && <button type="button" className="btn btn-sm btn-outline-danger" onClick={() => void forget()}>{t('account.twoStep.devices.forgetAll')}</button>}
        </>
      )}
    </div>
  );
}

function CodeField({ label, hint, value, onChange, errors }: { label: string; hint?: string; value: string; onChange: (value: string) => void; errors: string[] }) {
  return (
    <Field label={label} hint={hint} autoComplete="one-time-code" autoCapitalize="characters" spellCheck={false} maxLength={20} value={value}
      onChange={(e) => onChange(e.target.value)} errors={errors} />
  );
}

/** Drawn here in the browser: the key goes to no other service. Always dark on white, so every camera reads it. */
function QrCode({ text, label }: { text: string; label: string }) {
  const source = useMemo(() => `data:image/svg+xml,${encodeURIComponent(renderSVG(text, { border: 3 }))}`, [text]);
  return <img className="cx-two-step-qr" src={source} alt={label} width={200} height={200} />;
}

function RecoveryCodes({ codes, onDone }: { codes: string[]; onDone: () => void }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  const text = codes.join('\n');
  const download = () => {
    const url = URL.createObjectURL(new Blob([`${t('account.twoStep.fileTitle', { address: window.location.host })}\n\n${text}\n`], { type: 'text/plain' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'ruentis-recovery-codes.txt';
    link.click();
    URL.revokeObjectURL(url);
  };
  return (
    <>
      <h3 className="h6">{t('account.twoStep.codesTitle')}</h3>
      <p>{t('account.twoStep.codesHint')}</p>
      <ul className="cx-two-step-codes" aria-label={t('account.twoStep.codesTitle')}>
        {codes.map((code) => <li key={code}><code>{code}</code></li>)}
      </ul>
      <div className="d-flex flex-wrap gap-2 mb-3">
        <button type="button" className="btn btn-outline-secondary" onClick={() => void navigator.clipboard?.writeText(text).then(() => setCopied(true), () => setCopied(false))}>
          {t(copied ? 'account.twoStep.copied' : 'account.twoStep.copy')}
        </button>
        <button type="button" className="btn btn-outline-secondary" onClick={download}>{t('account.twoStep.download')}</button>
      </div>
      <button type="button" className="btn btn-primary" onClick={onDone}>{t('account.twoStep.saved')}</button>
    </>
  );
}
