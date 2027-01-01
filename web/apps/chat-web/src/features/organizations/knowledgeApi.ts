import type { KnowledgeSource } from '../../shared/api/contracts';
import { getJson, sendJson, uploadFile } from '../../shared/api/httpClient';

/** Phase 98: what AI answers of an organization may be based on. */
const base = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/knowledge`;
const one = (organizationId: string, id: string) => `${base(organizationId)}/${encodeURIComponent(id)}`;

export const listKnowledge = async (organizationId: string) => (await getJson<KnowledgeSource[]>(base(organizationId))).body ?? [];
export const readKnowledge = async (organizationId: string, id: string) => (await getJson<{ text: string }>(one(organizationId, id))).body!.text;
export const addQuestion = (organizationId: string, question: string, answer: string) => sendJson('POST', `${base(organizationId)}/questions`, { question, answer });
/** The server reads the page before it answers. */
export const addPage = (organizationId: string, address: string) => sendJson('POST', `${base(organizationId)}/pages`, { address }, { timeoutMs: 40_000 });
export const addDocument = (organizationId: string, file: File) => uploadFile(`${base(organizationId)}/documents`, file, file.name);
export const changeKnowledge = (organizationId: string, id: string, title: string, answer: string | null) => sendJson('PUT', one(organizationId, id), { title, answer });
export const replaceDocument = (organizationId: string, id: string, file: File) => uploadFile(`${one(organizationId, id)}/file`, file, file.name);
export const checkPage = async (organizationId: string, id: string) => (await sendJson<KnowledgeSource>('POST', `${one(organizationId, id)}/check`, undefined, { timeoutMs: 40_000 }))!;
export const withdrawKnowledge = (organizationId: string, id: string) => sendJson('DELETE', one(organizationId, id));
