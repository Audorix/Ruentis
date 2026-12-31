import { beforeAll, describe, expect, it } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import i18n, { initI18n } from '../../i18n/i18n';
import { json, mockFetch } from '../../test/fetchRoutes';
import { CaseCustomer } from './CaseCustomer';

describe('CaseCustomer (Phase 176)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });

  it('shows what the website signed about the customer', async () => {
    mockFetch({
      'GET /api/v1/support/conversations/c-1/customer': () =>
        json(200, { verified: true, customerId: 'u-1', email: 'dora@shop.example', details: [{ name: 'Plan', value: 'Business' }] }),
    });
    render(<CaseCustomer conversationId="c-1" />);
    expect(await screen.findByText('Customer details')).toBeInTheDocument();
    expect(screen.getByText('u-1')).toBeInTheDocument();
    expect(screen.getByText('Plan').nextElementSibling).toHaveTextContent('Business');
  });

  it('shows nothing for a visitor who is not signed in', async () => {
    const fetchMock = mockFetch({
      'GET /api/v1/support/conversations/c-2/customer': () => json(200, { verified: false, customerId: null, email: null, details: [] }),
    });
    const { container } = render(<CaseCustomer conversationId="c-2" />);
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(container).toBeEmptyDOMElement();
  });
});
