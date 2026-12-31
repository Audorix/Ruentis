import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { SupportCustomerResponse } from '../../shared/api/contracts';
import * as api from './businessApi';

/** Phase 176: who a signed-in customer is for the website, as its server signed it. Nothing for others. */
export function CaseCustomer({ conversationId }: { conversationId: string }) {
  const { t } = useTranslation();
  const [customer, setCustomer] = useState<SupportCustomerResponse | null>(null);
  useEffect(() => {
    let left = false;
    api.getSupportCustomer(conversationId).then((value) => !left && setCustomer(value), () => undefined);
    return () => {
      left = true;
    };
  }, [conversationId]);

  if (!customer?.verified) return null;
  const rows = [
    ...(customer.customerId ? [{ name: t('support.customer.id'), value: customer.customerId }] : []),
    ...(customer.email ? [{ name: t('support.customer.email'), value: customer.email }] : []),
    ...customer.details,
  ];
  return (
    <details className="cx-case-customer">
      <summary>{t('support.customer.title')}</summary>
      <dl className="row g-1 mb-0">
        {rows.map((row, index) => (
          <div key={index} className="col-sm-6 col-lg-4">
            <dt className="cx-meta">{row.name}</dt>
            <dd className="mb-1 text-break">{row.value}</dd>
          </div>
        ))}
      </dl>
      <p className="cx-meta mb-0">{t('support.customer.hint')}</p>
    </details>
  );
}
