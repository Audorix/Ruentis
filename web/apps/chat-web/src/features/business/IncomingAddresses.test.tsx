import { beforeAll, beforeEach, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { IncomingAddresses } from './IncomingAddresses';

const base = '/api/v1/channels/c-1/incoming-addresses';
const address = (id: string, name: string, ending: string) => ({ id, name, ending, createdAtUtc: '2026-12-31T10:00:00Z', lastUsedAtUtc: null });

beforeAll(async () => {
  await initI18n();
});

beforeEach(async () => {
  resetCsrfToken();
  await i18n.changeLanguage('en');
});

it('creates, replaces and removes an address, and shows each whole address only until it is saved', async () => {
  let list = [] as ReturnType<typeof address>[];
  const calls: string[] = [];
  mockFetch({
    'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
    [`GET ${base}`]: () => json(200, list),
    [`POST ${base}`]: (init) => {
      calls.push(`create ${String(init?.body)}`);
      list = [address('a-1', 'Monitoring', 'wxyz')];
      return json(201, { address: list[0], url: 'https://chat.test/api/v1/incoming/rtin_first-wxyz' });
    },
    [`POST ${base}/a-1/secret`]: () => {
      list = [address('a-1', 'Monitoring', 'abcd')];
      return json(200, { address: list[0], url: 'https://chat.test/api/v1/incoming/rtin_second-abcd' });
    },
    [`DELETE ${base}/a-1`]: () => {
      calls.push('remove');
      list = [];
      return new Response(null, { status: 204 });
    },
  });
  const user = userEvent.setup();
  render(<IncomingAddresses channelId="c-1" archived={false} />);

  await user.type(screen.getByLabelText('Name'), ' Monitoring ');
  await user.click(screen.getByRole('button', { name: 'Create address' }));
  expect(await screen.findByText('https://chat.test/api/v1/incoming/rtin_first-wxyz')).toBeInTheDocument();
  expect(await screen.findByText(/Address ends in wxyz · Never used/)).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'I have saved it' }));
  expect(screen.queryByText(/rtin_first/)).not.toBeInTheDocument();

  await user.click(screen.getByRole('button', { name: 'New address for Monitoring' }));
  await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'New address' }));
  expect(await screen.findByText(/rtin_second-abcd/)).toBeInTheDocument();
  expect(await screen.findByText(/Address ends in abcd/)).toBeInTheDocument();

  await user.click(screen.getByRole('button', { name: 'Remove Monitoring' }));
  await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove' }));
  await waitFor(() => expect(screen.queryByText(/Address ends in/)).not.toBeInTheDocument());
  expect(screen.queryByText(/rtin_second/)).not.toBeInTheDocument();
  expect(calls).toEqual(['create {"name":"Monitoring"}', 'remove']);
});

it('offers no new address in an archived channel', async () => {
  mockFetch({ [`GET ${base}`]: () => json(200, [address('a-1', 'Shop', 'wxyz')]) });
  render(<IncomingAddresses channelId="c-1" archived />);
  expect(await screen.findByText('Shop')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Create address' })).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Remove Shop' })).toBeInTheDocument();
});
