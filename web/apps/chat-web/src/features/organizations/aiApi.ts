import type { TFunction } from 'i18next';
import type { AiCapabilityResponse, AiReceiver, SpeechTrial } from '../../shared/api/contracts';
import { getJson, sendJson, uploadFile } from '../../shared/api/httpClient';

export type AiCapability = AiCapabilityResponse['capability'];

/** Phase 88: the organization's AI provider for translating messages, and (Phase 91) for speech-to-text. */
const url = (organizationId: string, capability: AiCapability) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/ai/${capability}`;

export interface AiInput {
  source: 'own' | 'shared';
  provider?: 'OpenAICompatible' | 'Anthropic';
  endpoint?: string;
  model?: string;
  /** Only when it is new. */
  key?: string;
  monthlyTokenLimit?: number;
  /** For speech. */
  monthlyMinuteLimit?: number;
}

export const getAi = async (organizationId: string, capability: AiCapability) => (await getJson<AiCapabilityResponse>(url(organizationId, capability))).body!;
export const saveAi = async (organizationId: string, capability: AiCapability, input: AiInput) => (await sendJson<AiCapabilityResponse>('PUT', url(organizationId, capability), input))!;
export const switchOffAi = (organizationId: string, capability: AiCapability) => sendJson('DELETE', url(organizationId, capability));

/** Phase 90: support cases translated both ways, or not. */
export const setSupportCases = async (organizationId: string, enabled: boolean) =>
  (await sendJson<AiCapabilityResponse>('PUT', `${url(organizationId, 'translation')}/support`, { enabled }))!;

/** Phases 92 and 93: members may have voice notes, or long recordings and videos, turned into text, or not. */
export const allowSpeech = async (organizationId: string, what: 'voiceNotes' | 'recordings', allowed: boolean) =>
  (await sendJson<AiCapabilityResponse>('PUT', `${url(organizationId, 'speech')}/${what === 'voiceNotes' ? 'voice-notes' : what}`, { allowed }))!;

/** Meeting notes from a transcript (Phase 95), drafts in support cases (Phase 97), and topics of support cases (Phase 100), and the assistant in website chats (Phase 101). */
export const allowAssistants = async (organizationId: string, what: 'meetingNotes' | 'supportHelp' | 'supportReports' | 'websiteAgent', allowed: boolean) =>
  (await sendJson<AiCapabilityResponse>('PUT', `${url(organizationId, 'assistants')}/${{ meetingNotes: 'meeting-notes', supportHelp: 'support-help', supportReports: 'support-reports', websiteAgent: 'website-agent' }[what]}`, { allowed }))!;

/** Phase 91: an owner's own try-out of speech-to-text. */
const trialUrl = (organizationId: string) => `${url(organizationId, 'speech')}/trial`;
export const getTrial = async (organizationId: string) => (await getJson<SpeechTrial>(trialUrl(organizationId))).body!.trial;
export const startTrial = async (organizationId: string, recording: File) => (await uploadFile<SpeechTrial>(trialUrl(organizationId), recording, recording.name)).trial;
export const changeTrial = async (organizationId: string, jobId: string, action: 'cancel' | 'retry') =>
  (await sendJson<SpeechTrial>('POST', `${trialUrl(organizationId)}/${jobId}/${action}`))!.trial;
export const removeTrial = (organizationId: string) => sendJson('DELETE', trialUrl(organizationId));

/** In words, who receives the text. */
export function receiverName(receiver: AiReceiver, t: TFunction): string {
  if (receiver.local) return t('ai.receiver.local');
  return receiver.provider === 'Anthropic' ? t('ai.receiver.claude', { host: receiver.host }) : receiver.host ?? '';
}
