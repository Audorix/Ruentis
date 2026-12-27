import type { MyGuestInvitationResponse, MyInvitationResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Invitations addressed to you: to an organization, and as a guest to one room. */

const id = encodeURIComponent;

export async function listMyInvitations(): Promise<MyInvitationResponse[]> {
  return (await getJson<MyInvitationResponse[]>('/api/v1/organizations/invitations')).body ?? [];
}

export const acceptInvitation = (invitationId: string) => sendJson('POST', `/api/v1/organizations/invitations/${id(invitationId)}/accept`);
export const declineInvitation = (invitationId: string) => sendJson('POST', `/api/v1/organizations/invitations/${id(invitationId)}/decline`);

export async function listMyGuestInvitations(): Promise<MyGuestInvitationResponse[]> {
  return (await getJson<MyGuestInvitationResponse[]>('/api/v1/guest-invitations')).body ?? [];
}

export async function acceptGuestInvitation(invitationId: string): Promise<string> {
  return (await sendJson<{ conversationId: string }>('POST', `/api/v1/guest-invitations/${id(invitationId)}/accept`))!.conversationId;
}

export const declineGuestInvitation = (invitationId: string) => sendJson('POST', `/api/v1/guest-invitations/${id(invitationId)}/decline`);
