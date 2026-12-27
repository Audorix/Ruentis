import type { ReportPageResponse, ReportReason, ReportResponse, OpenReportsResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Typed calls for reporting messages and people and reviewing the reports (Phase 131). */

const id = (value: string) => encodeURIComponent(value);
/** Reviews of one organization, or of the installation. */
const base = (organizationId: string | null) => (organizationId ? `/api/v1/organizations/${id(organizationId)}/reports` : '/api/v1/admin/reports');

export interface NewReport {
  conversationId?: string | null;
  messageId?: string | null;
  userId?: string | null;
  reason: ReportReason;
  comment?: string | null;
}

export const sendReport = (report: NewReport) => sendJson('POST', '/api/v1/reports', report);

export async function countOpenReports(): Promise<OpenReportsResponse> {
  return (await getJson<OpenReportsResponse>('/api/v1/reports/open')).body ?? { installation: 0, organizations: [] };
}

export async function listReports(organizationId: string | null, state: 'open' | 'closed', skip: number, take: number): Promise<ReportPageResponse> {
  return (await getJson<ReportPageResponse>(`${base(organizationId)}?state=${state}&skip=${skip}&take=${take}`)).body ?? { items: [], total: 0, open: 0 };
}

export type ReviewAction = 'delete-message' | 'remove-member' | 'disable-account';

export const reviewReport = (organizationId: string | null, reportId: string, action: ReviewAction) =>
  sendJson<ReportResponse>('POST', `${base(organizationId)}/${id(reportId)}/${action}`);

export const closeReport = (organizationId: string | null, reportId: string, note: string) =>
  sendJson<ReportResponse>('POST', `${base(organizationId)}/${id(reportId)}/close`, { note: note.trim() || null });
