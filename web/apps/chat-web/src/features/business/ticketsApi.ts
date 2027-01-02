import type { CaseTicketResponse, TicketActionResponse, TicketDraftResponse, TicketField, TicketSuggestionResponse, TicketSystemResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 86: the organization's ticketing system, and the ticket of a support case. */
const system = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/ticket-system`;
const ticket = (conversationId: string) => `/api/v1/support/conversations/${encodeURIComponent(conversationId)}/ticket`;

export interface TicketSystemInput {
  account: string;
  clientId: string;
  /** Only when it is new. */
  clientSecret?: string;
  fields: TicketField[];
}

export const getSystem = async (organizationId: string) => (await getJson<TicketSystemResponse>(system(organizationId))).body!;
export const saveSystem = async (organizationId: string, input: TicketSystemInput) => (await sendJson<TicketSystemResponse>('PUT', system(organizationId), input))!;
export const removeSystem = (organizationId: string) => sendJson('DELETE', system(organizationId));

export const getTicket = async (conversationId: string) => (await getJson<CaseTicketResponse>(ticket(conversationId))).body!;
export const getDraft = async (conversationId: string) => (await getJson<TicketDraftResponse>(`${ticket(conversationId)}/draft`)).body!;
export const createTicket = async (conversationId: string, subject: string, category: string, summary: string) =>
  (await sendJson<CaseTicketResponse>('POST', ticket(conversationId), { subject, category, summary }))!;
export const linkTicket = async (conversationId: string, reference: string) => (await sendJson<CaseTicketResponse>('PUT', ticket(conversationId), { reference }))!;
export const retryTicket = async (conversationId: string) => (await sendJson<CaseTicketResponse>('POST', `${ticket(conversationId)}/retry`))!;
/** Phase 103. The server gives up after 55 seconds. */
export const suggestTicket = async (conversationId: string, language: string) =>
  (await sendJson<TicketSuggestionResponse>('POST', `${ticket(conversationId)}/suggestion`, { language }, { timeoutMs: 75_000 }))!;
export const updateTicket = async (conversationId: string, text: string) => (await sendJson<CaseTicketResponse>('POST', `${ticket(conversationId)}/update`, { text }))!;
export const retryUpdate = async (conversationId: string) => (await sendJson<CaseTicketResponse>('POST', `${ticket(conversationId)}/update/retry`))!;
export const discardUpdate = (conversationId: string) => sendJson('DELETE', `${ticket(conversationId)}/update`);
export const listTicketActions = async (organizationId: string) =>
  (await getJson<TicketActionResponse[]>(`/api/v1/organizations/${encodeURIComponent(organizationId)}/support/ticket-actions`)).body!;
export const unlinkTicket = (conversationId: string) => sendJson('DELETE', ticket(conversationId));
