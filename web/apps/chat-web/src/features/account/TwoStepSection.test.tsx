import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { TwoStepSection } from './TwoStepSection';

const auth = vi.hoisted(() => ({ config: { rememberedDeviceDays: 0 } }));
vi.mock('../auth/AuthContext', () => ({ useAuth: () => auth }));

const path = '/api/v1/users/me/two-step';
const codes = ['22222-BBBBB', '33333-CCCCC'];
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };

describe('two-step sign-in in the account', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('is switched on with a QR code after the password, and shows the recovery codes once', async () => {
    let enabled = false;
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, { available: true, enabled, recoveryCodesLeft: enabled ? 2 : 0 }),
      [`POST ${path}/setup`]: (init) => JSON.parse(String(init?.body)).password === 'right'
        ? json(200, { key: 'ABCDEFGH', address: 'otpauth://totp/Ruentis:ada?secret=ABCDEFGH&issuer=Ruentis', ticket: 'ticket' })
        : json(400, { code: 'validation_failed', errors: { password: ['password_incorrect'] } }),
      [`POST ${path}/enable`]: (init) => {
        const body = JSON.parse(String(init?.body));
        if (body.code !== '123456' || body.ticket !== 'ticket') return json(400, { code: 'validation_failed', errors: { code: ['two_step_code_invalid'] } });
        enabled = true;
        return json(200, { codes });
      },
    });
    const u = userEvent.setup();
    render(<TwoStepSection />);

    await u.click(await screen.findByRole('button', { name: 'Turn on' }));
    await u.type(screen.getByLabelText('Current password'), 'wrong{Enter}');
    expect(await screen.findByText('The current password is incorrect.')).toBeInTheDocument();
    await u.clear(screen.getByLabelText('Current password'));
    await u.type(screen.getByLabelText('Current password'), 'right{Enter}');

    const image = await screen.findByRole('img', { name: 'QR code for your authenticator app' });
    expect(image.getAttribute('src')).toMatch(/^data:image\/svg/);
    expect(screen.getByText('ABCD EFGH')).toBeInTheDocument();
    await u.type(screen.getByLabelText('6-digit code'), '999999{Enter}');
    expect(await screen.findByText(/That code is not valid/)).toBeInTheDocument();
    await u.type(screen.getByLabelText('6-digit code'), '123456{Enter}');

    for (const code of codes) expect(await screen.findByText(code)).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'I saved them' }));
    expect(screen.queryByText(codes[0]!)).not.toBeInTheDocument();
    expect(screen.getByText('2 recovery codes left.')).toBeInTheDocument();
  });

  it('lists the devices that are not asked for a code, and forgets them', async () => {
    auth.config.rememberedDeviceDays = 30;
    const device = (id: string, description: string, current: boolean) => ({ id, description, current, lastSignInAtUtc: '2026-12-20T10:00:00Z', untilUtc: '2027-01-15T10:00:00Z' });
    let devices = [device('d-1', 'Firefox on Windows', true), device('d-2', 'Safari on iOS', false), device('d-3', 'Edge on Windows', false)];
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, { available: true, enabled: true, recoveryCodesLeft: 9 }),
      [`GET ${path}/devices`]: () => json(200, devices),
      [`DELETE ${path}/devices/d-2`]: () => {
        devices = devices.filter((d) => d.id !== 'd-2');
        return new Response(null, { status: 204 });
      },
      [`DELETE ${path}/devices`]: () => {
        devices = [];
        return new Response(null, { status: 204 });
      },
    });
    const u = userEvent.setup();
    render(<TwoStepSection />);
    const list = await screen.findByRole('list', { name: 'Remembered devices' });
    expect(list).toHaveTextContent(/Firefox on Windows.*This device.*Until Jan 15, 2027/);
    await u.click(screen.getByRole('button', { name: 'Forget Safari on iOS' }));
    await vi.waitFor(() => expect(screen.queryByText('Safari on iOS')).not.toBeInTheDocument());
    await u.click(screen.getByRole('button', { name: 'Forget all' }));
    expect(await screen.findByText(/No device is remembered/)).toBeInTheDocument();
    auth.config.rememberedDeviceDays = 0;
  });

  it('is switched off with the password and a code', async () => {
    let enabled = true;
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, { available: true, enabled, recoveryCodesLeft: 9 }),
      [`POST ${path}/disable`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        enabled = false;
        return new Response(null, { status: 204 });
      },
    });
    const u = userEvent.setup();
    render(<TwoStepSection />);
    await u.click(await screen.findByRole('button', { name: 'Turn off' }));
    expect(screen.getByRole('button', { name: 'Turn off' })).toBeDisabled();
    await u.type(screen.getByLabelText('Current password'), 'right');
    await u.type(screen.getByLabelText('6-digit code or recovery code'), '123456');
    await u.click(screen.getByRole('button', { name: 'Turn off' }));
    expect(await screen.findByText('Two-step sign-in is off.')).toBeInTheDocument();
    expect(sent).toEqual([{ password: 'right', code: '123456' }]);
  });

  it('is not offered to accounts without a password', async () => {
    mockFetch({ [`GET ${path}`]: () => json(200, { available: false, enabled: false, recoveryCodesLeft: 0 }) });
    render(<TwoStepSection />);
    expect(await screen.findByText(/You sign in with another service/)).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});
