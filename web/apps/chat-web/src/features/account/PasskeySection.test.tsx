import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n, loadTextSections } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { toBytes, toText } from '../auth/passkeys';
import { PasskeySection } from './PasskeySection';

const auth = vi.hoisted(() => ({ config: { passkeyDomain: 'localhost' as string | null } }));
vi.mock('../auth/AuthContext', () => ({ useAuth: () => auth }));

const path = '/api/v1/users/me/passkeys';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const twoStep = (enabled: boolean, available = true) => ({ 'GET /api/v1/users/me/two-step': () => json(200, { available, enabled, recoveryCodesLeft: 0 }) });
const bytes = (text: string) => new TextEncoder().encode(text).buffer as ArrayBuffer;
const laptop = { id: 'aWQx', name: 'Laptop', createdAtUtc: '2026-12-30T10:00:00Z', synced: false };

describe('passkeys in the account', () => {
  const create = vi.fn();
  beforeAll(async () => {
    await initI18n();
    await loadTextSections('pages');
  });
  beforeEach(async () => {
    resetCsrfToken();
    create.mockReset();
    auth.config.passkeyDomain = 'localhost';
    vi.stubGlobal('PublicKeyCredential', function PublicKeyCredential() {});
    Object.defineProperty(navigator, 'credentials', { configurable: true, value: { create } });
    await i18n.changeLanguage('en');
  });
  afterEach(() => vi.unstubAllGlobals());

  it('converts between bytes and the text the server uses', () => {
    const all = Uint8Array.from({ length: 256 }, (_, i) => i);
    const text = toText(all.buffer);
    expect(text).not.toMatch(/[+/=]/);
    expect([...toBytes(text)]).toEqual([...all]);
  });

  it('adds one after the password and a code, with a name', async () => {
    let added = false;
    const onChanged = vi.fn();
    create.mockResolvedValue({
      id: 'aWQx', rawId: bytes('id1'), type: 'public-key', authenticatorAttachment: 'platform',
      response: { clientDataJSON: bytes('client'), attestationObject: bytes('attestation'), getTransports: () => ['internal'] },
    });
    const sent: Record<string, unknown>[] = [];
    mockFetch({
      ...csrf,
      ...twoStep(true),
      [`GET ${path}`]: () => json(200, added ? [laptop] : []),
      [`POST ${path}/options`]: (init) => {
        const body = JSON.parse(String(init?.body));
        sent.push(body);
        if (body.password !== 'right') return json(400, { code: 'validation_failed', errors: { password: ['password_incorrect'] } });
        return json(200, { ticket: 'ticket', options: { challenge: 'AQID', rp: { id: 'localhost', name: 'localhost' }, user: { id: 'BAUG', name: 'ada', displayName: 'Ada' }, pubKeyCredParams: [] } });
      },
      [`POST ${path}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        added = true;
        return json(200, laptop);
      },
    });
    const u = userEvent.setup();
    render(<PasskeySection onChanged={onChanged} />);

    await u.click(await screen.findByRole('button', { name: 'Add a passkey' }));
    await u.type(screen.getByLabelText('Name'), 'Laptop');
    await u.type(screen.getByLabelText('Current password'), 'wrong');
    await u.type(screen.getByLabelText('6-digit code or recovery code'), '123456');
    await u.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByText('The current password is incorrect.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    await u.clear(screen.getByLabelText('Current password'));
    await u.type(screen.getByLabelText('Current password'), 'right');
    await u.type(screen.getByLabelText('6-digit code or recovery code'), '123457');
    await u.click(screen.getByRole('button', { name: 'Next' }));

    expect(await screen.findByText('The passkey “Laptop” was added.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Remove Laptop' })).toBeInTheDocument();
    expect(onChanged).toHaveBeenCalledOnce();
    const asked = create.mock.calls[0]![0].publicKey;
    expect([...asked.challenge]).toEqual([1, 2, 3]);
    expect([...asked.user.id]).toEqual([4, 5, 6]);
    expect(sent[1]).toEqual({ password: 'right', code: '123457' });
    expect(sent[2]).toMatchObject({ ticket: 'ticket', name: 'Laptop', credential: { id: 'aWQx', rawId: 'aWQx', response: { clientDataJSON: toText(bytes('client')), transports: ['internal'] } } });
  });

  it('says so when the browser dialog was closed or the key is already there', async () => {
    mockFetch({
      ...csrf, ...twoStep(false), [`GET ${path}`]: () => json(200, []),
      [`POST ${path}/options`]: () => json(200, { ticket: 't', options: { challenge: 'AQID', user: { id: 'BAUG' } } }),
    });
    const u = userEvent.setup();
    render(<PasskeySection />);
    await u.click(await screen.findByRole('button', { name: 'Add a passkey' }));
    await u.type(screen.getByLabelText('Current password'), 'right');
    create.mockRejectedValueOnce(new DOMException('', 'NotAllowedError'));
    await u.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No passkey was used.');
    create.mockRejectedValueOnce(new DOMException('', 'InvalidStateError'));
    await u.click(screen.getByRole('button', { name: 'Next' }));
    await vi.waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('already has a passkey'));
  });

  it('renames and removes one, and says that the password alone still works', async () => {
    let keys = [laptop];
    mockFetch({
      ...csrf, ...twoStep(false), [`GET ${path}`]: () => json(200, keys),
      [`PUT ${path}/aWQx`]: (init) => {
        keys = [{ ...laptop, ...JSON.parse(String(init?.body)) }];
        return new Response(null, { status: 204 });
      },
      [`POST ${path}/aWQx/remove`]: () => {
        keys = [];
        return new Response(null, { status: 204 });
      },
    });
    const u = userEvent.setup();
    render(<PasskeySection />);
    expect(await screen.findByText(/Your password still signs you in by itself/)).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'Rename Laptop' }));
    await u.clear(screen.getByLabelText('Name'));
    await u.type(screen.getByLabelText('Name'), 'Old laptop{Enter}');
    await u.click(await screen.findByRole('button', { name: 'Remove Old laptop' }));
    expect(screen.queryByLabelText('6-digit code or recovery code')).not.toBeInTheDocument();
    await u.type(screen.getByLabelText('Current password'), 'right{Enter}');
    expect(await screen.findByText('The passkey “Old laptop” was removed.')).toBeInTheDocument();
  });

  it('is not offered to accounts without a password, at another address or where there are none', async () => {
    mockFetch({ ...csrf, ...twoStep(false, false), [`GET ${path}`]: () => json(200, []) });
    const first = render(<PasskeySection />);
    expect(await screen.findByText(/You sign in with another service/)).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    first.unmount();

    auth.config.passkeyDomain = 'chat.example.org';
    mockFetch({ ...csrf, ...twoStep(false), [`GET ${path}`]: () => json(200, []) });
    const second = render(<PasskeySection />);
    expect(await screen.findByText(/open chat.example.org/)).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    second.unmount();

    auth.config.passkeyDomain = null;
    const { container } = render(<PasskeySection />);
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(container).toBeEmptyDOMElement();
  });
});
