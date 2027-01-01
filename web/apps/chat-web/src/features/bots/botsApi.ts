import type { AvailableBotResponse, BotResponse, ChoosableBotPlaces } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 170: the bots of an organization. */
const base = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/bots`;
const one = (organizationId: string, id: string) => `${base(organizationId)}/${encodeURIComponent(id)}`;

/** Phase 96: an AI assistant works only in these places. */
export interface AiLimits {
  groups: boolean;
  support: boolean;
  /** Phase 98: reads the approved knowledge. */
  knowledge: boolean;
  workspaceIds: string[];
  channelIds: string[];
}

export interface BotSettings {
  description: string;
  managersMayAdd: boolean;
  directChats: boolean;
  /** null for a bot without AI. */
  ai: AiLimits | null;
}

export const listBots = async (organizationId: string) => (await getJson<BotResponse[]>(base(organizationId))).body ?? [];
export const createBot = async (organizationId: string, input: BotSettings & { name: string }) => (await sendJson<{ key: string }>('POST', base(organizationId), input))!.key;
export const changeBot = (organizationId: string, id: string, input: BotSettings & { paused: boolean }) => sendJson('PUT', one(organizationId, id), input);
export const replaceBotKey = async (organizationId: string, id: string) => (await sendJson<{ key: string }>('POST', `${one(organizationId, id)}/key`))!.key;
export const withdrawBot = (organizationId: string, id: string) => sendJson('DELETE', one(organizationId, id));

export const listBotPlaces = async (organizationId: string) => (await getJson<ChoosableBotPlaces>(`${base(organizationId)}/places`)).body!;

/** What a member can use: add to a conversation they manage, or chat with. */
export const listAvailableBots = async (organizationId: string) => (await getJson<AvailableBotResponse[]>(`${base(organizationId)}/available`)).body ?? [];
/** Those that can be added to this group or channel. */
export const listBotsFor = async (conversationId: string) => (await getJson<AvailableBotResponse[]>(`/api/v1/conversations/${encodeURIComponent(conversationId)}/bots/available`)).body ?? [];
export const addBot = (conversationId: string, botId: string) => sendJson('POST', `/api/v1/conversations/${encodeURIComponent(conversationId)}/bots`, { botId });
