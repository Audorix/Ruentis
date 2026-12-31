import type { AvailableBotResponse, BotResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 170: the bots of an organization. */
const base = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/bots`;
const one = (organizationId: string, id: string) => `${base(organizationId)}/${encodeURIComponent(id)}`;

export interface BotSettings {
  description: string;
  managersMayAdd: boolean;
  directChats: boolean;
}

export const listBots = async (organizationId: string) => (await getJson<BotResponse[]>(base(organizationId))).body ?? [];
export const createBot = async (organizationId: string, input: BotSettings & { name: string }) => (await sendJson<{ key: string }>('POST', base(organizationId), input))!.key;
export const changeBot = (organizationId: string, id: string, input: BotSettings & { paused: boolean }) => sendJson('PUT', one(organizationId, id), input);
export const replaceBotKey = async (organizationId: string, id: string) => (await sendJson<{ key: string }>('POST', `${one(organizationId, id)}/key`))!.key;
export const withdrawBot = (organizationId: string, id: string) => sendJson('DELETE', one(organizationId, id));

/** What a member can use: add to a conversation they manage, or chat with. */
export const listAvailableBots = async (organizationId: string) => (await getJson<AvailableBotResponse[]>(`${base(organizationId)}/available`)).body ?? [];
export const addBot = (conversationId: string, botId: string) => sendJson('POST', `/api/v1/conversations/${encodeURIComponent(conversationId)}/bots`, { botId });
