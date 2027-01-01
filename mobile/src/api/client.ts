import type { CsrfTokenResponse, ProblemDocument } from '@contracts';
import { Platform } from 'react-native';
import { FileUpload } from './fileUpload';

/** The list of signed-in devices names the app by it (Phase 143); the server keeps no more than that. */
export const userAgent = `Ruentis (${Platform.OS === 'ios' ? 'iPhone' : 'Android'})`;

export type ApiFailureKind = 'network' | 'timeout' | 'http';

/** A failed API call; screens show `code` through the error messages in i18n. */
export class ApiError extends Error {
  readonly kind: ApiFailureKind;
  readonly status: number | undefined;
  readonly code: string | undefined;
  /** What was wrong with each field, for `validation_failed`. */
  readonly errors: Record<string, string[]> | undefined;

  constructor(kind: ApiFailureKind, options: { status?: number; code?: string; errors?: Record<string, string[]>; cause?: unknown } = {}) {
    super(`API request failed (${kind}${options.status ? ` ${options.status}` : ''})`, { cause: options.cause });
    this.name = 'ApiError';
    this.kind = kind;
    this.status = options.status;
    this.code = options.code;
    this.errors = options.errors;
  }
}

/** No answer from the server: nothing is wrong with the request itself. */
export const isUnreachable = (error: unknown) => error instanceof ApiError && error.kind !== 'http';

export type Fetch = typeof fetch;

/**
 * The Ruentis API as the web app uses it: the cookie session (kept by the platform's cookie
 * store) and the antiforgery header on every state-changing request.
 */
export class ApiClient {
  private csrf: { token: string; header: string } | null = null;
  /** Told about every answer of the server (Phase 133): a 401 may mean the session ended. */
  onAnswer: ((status: number) => void) | null = null;

  /** The server holds the person back until they use two-step sign-in (Phase 156). */
  onHeldBack: (() => void) | null = null;

  constructor(
    readonly baseUrl: string,
    private readonly fetcher: Fetch = (input, init) => fetch(input, init),
    private readonly language: () => string | undefined = () => undefined,
    private readonly timeoutMs = 15000,
  ) {}

  url(path: string): string {
    return `${this.baseUrl}${path}`;
  }

  /** The antiforgery token is bound to the signed-in identity: forget it after sign-in and sign-out. */
  resetCsrf(): void {
    this.csrf = null;
  }

  async get<T>(path: string): Promise<T | undefined> {
    return this.request<T>('GET', path);
  }

  /**
   * POST/PUT/DELETE with the antiforgery header; a stale token is fetched again once. A `FileUpload`
   * body is sent as a multipart upload (with a longer time limit).
   */
  async send<T>(method: 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown, timeoutMs?: number): Promise<T | undefined> {
    for (let attempt = 0; ; attempt++) {
      if (!this.csrf) {
        const token = await this.request<CsrfTokenResponse>('GET', '/api/v1/auth/csrf');
        if (!token) throw new ApiError('http', { code: 'csrf_token_invalid' });
        this.csrf = { token: token.token, header: token.headerName };
      }
      try {
        return await this.request<T>(method, path, body, { [this.csrf.header]: this.csrf.token }, timeoutMs);
      } catch (error) {
        if (attempt === 0 && error instanceof ApiError && error.code === 'csrf_token_invalid') {
          this.resetCsrf();
          continue;
        }
        throw error;
      }
    }
  }

  /** A file's bytes (downloads use the same cookie session as every other call). */
  async bytes(path: string): Promise<ArrayBuffer> {
    const response = await this.fetchRaw('GET', path, undefined, { Accept: '*/*' }, 120000);
    if (!response.ok) throw await this.failure(response);
    return response.arrayBuffer();
  }

  /** `no-store`: Android would otherwise keep answers with messages in its cache, also after signing out (Phase 144). */
  private async request<T>(method: string, path: string, body?: unknown, extraHeaders: Record<string, string> = {}, timeoutMs?: number): Promise<T | undefined> {
    const upload = body instanceof FileUpload;
    const response = await this.fetchRaw(method, path, body, { Accept: 'application/json', 'Cache-Control': 'no-store', ...extraHeaders }, timeoutMs ?? (upload ? 120000 : this.timeoutMs));
    if (!response.ok) throw await this.failure(response);
    // The API never answers with a page: this is a Wi-Fi sign-in page or a proxy in its place.
    if (isPage(response)) throw new ApiError('network');
    return readJson<T>(response);
  }

  private async fetchRaw(method: string, path: string, body: unknown, headers: Record<string, string>, timeoutMs: number): Promise<Response> {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    headers['User-Agent'] = userAgent;
    const language = this.language();
    if (language) headers['Accept-Language'] = language;
    if (body !== undefined) headers['Content-Type'] = body instanceof FileUpload ? body.contentType : 'application/json';
    try {
      const content = body instanceof FileUpload ? await body.body() : body === undefined ? undefined : JSON.stringify(body);
      const response = await this.fetcher(this.url(path), {
        method,
        headers,
        credentials: 'include',
        signal: controller.signal,
        ...(content !== undefined ? { body: content } : {}),
      });
      this.onAnswer?.(response.status);
      return response;
    } catch (error) {
      throw new ApiError(controller.signal.aborted ? 'timeout' : 'network', { cause: error });
    } finally {
      clearTimeout(timer);
    }
  }

  private async failure(response: Response): Promise<ApiError> {
    const parsed = await readJson<ProblemDocument>(response);
    const problem = parsed && typeof parsed === 'object' && 'code' in parsed ? (parsed as ProblemDocument) : undefined;
    if (problem?.code === 'two_step_setup_required') this.onHeldBack?.();
    return new ApiError('http', { status: response.status, ...(problem?.code ? { code: problem.code } : {}), ...(problem?.errors ? { errors: problem.errors } : {}) });
  }
}

const isPage = (response: Response): boolean => (response.headers.get('content-type') ?? '').includes('text/html');

async function readJson<T>(response: Response): Promise<T | undefined> {
  const type = response.headers.get('content-type') ?? '';
  if (!type.includes('json')) return undefined;
  try {
    return (await response.json()) as T;
  } catch {
    return undefined;
  }
}
