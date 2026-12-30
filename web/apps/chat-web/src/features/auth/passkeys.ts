import type { TFunction } from 'i18next';
import type { AuthConfigurationResponse, CurrentUserResponse, PasskeyRequestResponse, PasskeyResponse } from '../../shared/api/contracts';
import { ApiError, getJson, resetCsrfToken, sendJson } from '../../shared/api/httpClient';
import { errorMessage } from './errors';

/**
 * Passkeys and security keys (Phase 158): the browser's own dialog between two requests. The server
 * speaks WebAuthn JSON, where bytes are base64url; not every browser converts that by itself.
 */

const path = '/api/v1/users/me/passkeys';
const signInPath = '/api/v1/auth/passkey';

/** A passkey belongs to one domain: at another address of the same server the browser would refuse it. */
export const passkeysWork = (config: AuthConfigurationResponse | null): boolean =>
  !!config?.passkeyDomain && config.passkeyDomain === window.location.hostname && typeof window.PublicKeyCredential === 'function';

export function toBytes(text: string): Uint8Array<ArrayBuffer> {
  const binary = atob(text.replace(/-/g, '+').replace(/_/g, '/'));
  return Uint8Array.from(binary, (c) => c.charCodeAt(0));
}

export function toText(bytes: ArrayBuffer): string {
  let binary = '';
  for (const byte of new Uint8Array(bytes)) binary += String.fromCharCode(byte);
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

interface JsonDescriptor {
  type: 'public-key';
  id: string;
  transports?: AuthenticatorTransport[];
}

const descriptors = (list: JsonDescriptor[] | null | undefined) => (list ?? []).map((item) => ({ ...item, id: toBytes(item.id) }));

/** The browser says no more than this, so that a page cannot find out which keys someone has. */
function explain(error: unknown, otherwise: string): ApiError {
  const name = (error as { name?: string } | null)?.name;
  const code = name === 'NotAllowedError' || name === 'AbortError' ? 'passkey_cancelled' : name === 'InvalidStateError' ? 'passkey_exists' : otherwise;
  return new ApiError('http', { code, cause: error });
}

const common = (credential: PublicKeyCredential) => ({
  id: credential.id,
  rawId: toText(credential.rawId),
  type: credential.type,
  authenticatorAttachment: credential.authenticatorAttachment,
  clientExtensionResults: {},
});

async function create(options: Record<string, unknown>) {
  const given = options as unknown as PublicKeyCredentialCreationOptions & { challenge: string; user: { id: string }; excludeCredentials?: JsonDescriptor[] };
  let credential: PublicKeyCredential | null;
  try {
    credential = (await navigator.credentials.create({
      publicKey: {
        ...given,
        challenge: toBytes(given.challenge),
        user: { ...given.user, id: toBytes(given.user.id) },
        excludeCredentials: descriptors(given.excludeCredentials),
      } as PublicKeyCredentialCreationOptions,
    })) as PublicKeyCredential | null;
  } catch (error) {
    throw explain(error, 'passkey_not_added');
  }
  if (!credential) throw new ApiError('http', { code: 'passkey_cancelled' });
  const response = credential.response as AuthenticatorAttestationResponse;
  return {
    ...common(credential),
    response: {
      clientDataJSON: toText(response.clientDataJSON),
      attestationObject: toText(response.attestationObject),
      transports: response.getTransports?.() ?? [],
    },
  };
}

async function get(options: Record<string, unknown>) {
  const given = options as unknown as PublicKeyCredentialRequestOptions & { challenge: string; allowCredentials?: JsonDescriptor[] };
  let credential: PublicKeyCredential | null;
  try {
    credential = (await navigator.credentials.get({
      publicKey: { ...given, challenge: toBytes(given.challenge), allowCredentials: descriptors(given.allowCredentials) } as PublicKeyCredentialRequestOptions,
    })) as PublicKeyCredential | null;
  } catch (error) {
    throw explain(error, 'passkey_not_accepted');
  }
  if (!credential) throw new ApiError('http', { code: 'passkey_cancelled' });
  const response = credential.response as AuthenticatorAssertionResponse;
  return {
    ...common(credential),
    response: {
      clientDataJSON: toText(response.clientDataJSON),
      authenticatorData: toText(response.authenticatorData),
      signature: toText(response.signature),
      userHandle: response.userHandle ? toText(response.userHandle) : null,
    },
  };
}

export async function listPasskeys(): Promise<PasskeyResponse[]> {
  return (await getJson<PasskeyResponse[]>(path)).body ?? [];
}

export async function addPasskey(password: string, code: string | undefined, name: string): Promise<PasskeyResponse> {
  const { options, ticket } = (await sendJson<PasskeyRequestResponse>('POST', `${path}/options`, { password, code }))!;
  return (await sendJson<PasskeyResponse>('POST', path, { ticket, credential: await create(options), name }))!;
}

export async function renamePasskey(id: string, name: string): Promise<void> {
  await sendJson('PUT', `${path}/${encodeURIComponent(id)}`, { name });
}

export async function removePasskey(id: string, password: string, code: string | undefined): Promise<void> {
  await sendJson('POST', `${path}/${encodeURIComponent(id)}/remove`, { password, code });
}

async function askForPasskey() {
  const { options, ticket } = (await sendJson<PasskeyRequestResponse>('POST', `${signInPath}/options`, {}))!;
  return { ticket, credential: await get(options) };
}

export async function signInWithPasskey(rememberMe: boolean): Promise<CurrentUserResponse> {
  const user = (await sendJson<CurrentUserResponse>('POST', signInPath, { ...(await askForPasskey()), rememberMe }))!;
  resetCsrfToken();
  return user;
}

/** For the mobile app, which opened this page with `app`: the address that leads back to it. */
export async function signInForApp(app: string): Promise<string> {
  return (await sendJson<{ address: string }>('POST', `${signInPath}/app`, { ...(await askForPasskey()), app }))!.address;
}

/** The texts load with the pages that use passkeys; they are not in the first download. */
export function passkeyMessage(error: unknown, t: TFunction): string {
  const key = error instanceof ApiError && error.code ? `passkeys.errors.${error.code}` : '';
  const text = key ? t(key) : '';
  return text && text !== key ? text : errorMessage(error, t);
}
