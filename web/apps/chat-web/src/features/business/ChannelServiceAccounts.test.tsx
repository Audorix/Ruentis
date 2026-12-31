import { beforeAll, beforeEach, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { ChannelServiceAccounts } from './ChannelServiceAccounts';

const base = '/api/v1/channels/c-1/service-accounts';

beforeAll(async () => {
  await initI18n();
});

beforeEach(async () => {
  resetCsrfToken();
  await i18n.changeLanguage('en');
});

it('stops a service account in the channel after asking, and shows nothing without one', async () => {
  let list = [{ id: 'a-1', name: 'Shop', lastUsedAtUtc: null }];
  mockFetch({
    'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
    [`GET ${base}`]: () => json(200, list),
    [`DELETE ${base}/a-1`]: () => { list = []; return new Response(null, { status: 204 }); },
  });
  const user = userEvent.setup();
  render(<ChannelServiceAccounts channelId="c-1" />);
  await user.click(await screen.findByRole('button', { name: 'Stop Shop in this channel' }));
  await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Stop' }));
  await waitFor(() => expect(screen.queryByText('Service accounts')).not.toBeInTheDocument());
});
