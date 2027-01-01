import type { KnowledgeSource, KnowledgeTestResult, KnowledgeTests } from '../../shared/api/contracts';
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

/** Phase 99: test questions for the answers. */
const tests = (organizationId: string) => `${base(organizationId)}/tests`;
const run = (organizationId: string, id: string) => `${tests(organizationId)}/runs/${encodeURIComponent(id)}`;
export const getTests = async (organizationId: string) => (await getJson<KnowledgeTests>(tests(organizationId))).body!;
export const saveTest = async (organizationId: string, id: string | null, question: string, expected: string) =>
  (await sendJson<KnowledgeTests>(id ? 'PUT' : 'POST', id ? `${tests(organizationId)}/${encodeURIComponent(id)}` : tests(organizationId), { question, expected: expected.trim() || null }))!;
export const deleteTest = (organizationId: string, id: string) => sendJson('DELETE', `${tests(organizationId)}/${encodeURIComponent(id)}`);
export const startTests = async (organizationId: string, language: string) => (await sendJson<KnowledgeTests>('POST', `${tests(organizationId)}/runs`, { language }))!;
export const stopTests = async (organizationId: string, id: string) => (await sendJson<KnowledgeTests>('POST', `${run(organizationId, id)}/cancel`))!;
export const getTestResults = async (organizationId: string, id: string) => (await getJson<KnowledgeTestResult[]>(run(organizationId, id))).body ?? [];
