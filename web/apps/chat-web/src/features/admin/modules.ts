import { getJson, sendJson } from '../../shared/api/httpClient';

/** Pages and permissions that installed modules add (Phase 173, docs/modules.md). */

export interface ModulePage {
  module: string;
  name: string;
  title: string;
  script: string;
  style: string | null;
}

export interface Modules {
  pages: ModulePage[];
  organizationPermissions: { key: string; description: string }[];
}

export interface InstalledModule {
  id: string;
  name: string;
  version: string;
  state: 'running' | 'starting' | 'needs_database_update' | 'database_error' | 'failed';
  problem: string | null;
}

const none: Modules = { pages: [], organizationPermissions: [] };

/** An older server does not know the address: then there are no modules. */
export const getModules = () => getJson<Modules>('/api/v1/modules').then((r) => r.body ?? none, () => none);
export const getInstalledModules = () => getJson<InstalledModule[]>('/api/v1/admin/modules').then((r) => r.body ?? [], () => []);

export const modulePageUrl = (page: ModulePage) => `/admin?${new URLSearchParams({ tab: 'module', page: `${page.module}/${page.name}` }).toString()}`;
export const findModulePage = (pages: readonly ModulePage[], address: string | null) => pages.find((p) => `${p.module}/${p.name}` === address);

/** What a module's page gets from the app. It is a promise to modules: add to it, never change it. */
export interface ModuleContext {
  language: string;
  /** Requests below /api/v1/modules/{id}; a rejected promise has the HTTP status in `status`. */
  get: <T>(path: string) => Promise<T | undefined>;
  send: <T>(method: 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown) => Promise<T | undefined>;
}

export interface ModuleScript {
  mount: (element: HTMLElement, context: ModuleContext) => void | (() => void);
}

export function moduleContext(module: string, language: string): ModuleContext {
  const base = `/api/v1/modules/${module}`;
  return {
    language,
    get: async <T>(path: string) => (await getJson<T>(base + path)).body,
    send: <T>(method: 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown) => sendJson<T>(method, base + path, body),
  };
}

/** Its own function, so tests can put another one in its place. */
export const loader = {
  load: (address: string): Promise<ModuleScript> => import(/* @vite-ignore */ address) as Promise<ModuleScript>,
};
