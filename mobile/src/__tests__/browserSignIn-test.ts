import type { AuthConfigurationResponse } from '@contracts';
import { ApiClient } from '../api/client';
import { redirectSystemPath } from '../app/+native-intent';
import { browserProviders, emailDomain, finishSignIn, offersPasskeys, onArrived, openServerPage, openSignIn, returnValue, takeArrived } from '../browserSignIn';

const mockStored = new Map<string, string>();
jest.mock('expo-secure-store', () => ({
  getItemAsync: (key: string) => Promise.resolve(mockStored.get(key) ?? null),
  setItemAsync: (key: string, value: string) => Promise.resolve(void mockStored.set(key, value)),
  deleteItemAsync: (key: string) => Promise.resolve(void mockStored.delete(key)),
}));
jest.mock('expo-crypto', () => ({
  CryptoDigestAlgorithm: { SHA256: 'SHA-256' },
  CryptoEncoding: { BASE64: 'base64' },
  getRandomBytes: (n: number) => jest.requireActual('node:crypto').randomBytes(n),
  digestStringAsync: (_: string, text: string) => Promise.resolve(jest.requireActual('node:crypto').createHash('sha256').update(text).digest('base64')),
}));
const { createHash } = jest.requireActual('node:crypto');
const mockOpen = jest.fn();
jest.mock('expo-web-browser', () => ({ openAuthSessionAsync: (...args: unknown[]) => mockOpen(...args) }));

const config = (externalProviders: string[], appSignIn: boolean | undefined = true) => ({ externalProviders, appSignIn }) as unknown as AuthConfigurationResponse;
const user = { id: 'u1', email: 'ana@example.org' };

function server(answer: () => Response = () => Response.json(user)) {
  const calls: { path: string; body: unknown }[] = [];
  const api = new ApiClient('https://chat.test', (input, init) => {
    const path = String(input).replace('https://chat.test', '');
    if (path === '/api/v1/auth/csrf') return Promise.resolve(Response.json({ token: 't', headerName: 'X-CSRF-TOKEN' }));
    calls.push({ path, body: JSON.parse(String(init?.body)) });
    return Promise.resolve(answer());
  });
  return { api, calls };
}

beforeEach(() => {
  mockStored.clear();
  mockOpen.mockReset();
  takeArrived();
});

describe('browserProviders', () => {
  it('offers what the server has, on Android', () => {
    expect(browserProviders(config(['google', 'microsoft']), 'android')).toEqual(['google', 'microsoft']);
  });

  it('offers Google and Microsoft on iPhones only together with Apple, which comes first', () => {
    expect(browserProviders(config(['google', 'microsoft']), 'ios')).toEqual([]);
    expect(browserProviders(config(['google', 'microsoft', 'apple']), 'ios')).toEqual(['apple', 'google', 'microsoft']);
  });

  it('offers nothing on a server that cannot hand the sign-in to the app', () => {
    expect(browserProviders({ ...config(['google']), appSignIn: undefined } as AuthConfigurationResponse, 'android')).toEqual([]);
    expect(browserProviders(null, 'android')).toEqual([]);
  });
});

describe('offersPasskeys', () => {
  it('needs a server with a passkey domain that can hand the sign-in to the app', () => {
    expect(offersPasskeys({ ...config([]), passkeyDomain: 'chat.test' })).toBe(true);
    expect(offersPasskeys({ ...config([]), passkeyDomain: null })).toBe(false);
    expect(offersPasskeys(config([]))).toBe(false); // A server before 2.1.
    expect(offersPasskeys(null)).toBe(false);
  });
});

describe('emailDomain', () => {
  it('takes the domain of a complete address only', () => {
    expect(emailDomain(' ana@Acme.Example ')).toBe('acme.example');
    for (const text of ['', 'ana', 'ana@', 'ana@acme', 'a b@acme.example', '@acme.example']) expect(emailDomain(text)).toBeNull();
  });
});

describe('returnValue', () => {
  it('reads the values of our own return address only', () => {
    expect(returnValue('ruentis://signed-in?code=a%2Bb', 'code')).toBe('a+b');
    expect(returnValue('ruentis://signed-in?error=x&code=c#top', 'code')).toBe('c');
    expect(returnValue('ruentis://signed-in?code=%', 'code')).toBeNull();
    expect(returnValue('ruentis://signed-in-elsewhere?code=c', 'code')).toBeNull();
    expect(returnValue('https://evil.example/?code=c', 'code')).toBeNull();
  });
});

describe('signing in through the browser', () => {
  it('sends only the hash of its secret along and exchanges the code with the secret', async () => {
    mockOpen.mockResolvedValue({ type: 'success', url: 'ruentis://signed-in?code=c1' });
    const { api, calls } = server();
    const address = await openSignIn(api, '/api/v1/auth/external/google');
    const [url, back] = mockOpen.mock.calls[0] as [string, string];
    expect(back).toBe('ruentis://signed-in');
    expect(url).toMatch(/^https:\/\/chat\.test\/api\/v1\/auth\/external\/google\?app=[A-Za-z0-9_-]{43}$/);

    expect(await finishSignIn(api, address!)).toEqual(user);
    const { code, verifier } = calls[0]!.body as { code: string; verifier: string };
    expect(calls[0]!.path).toBe('/api/v1/auth/app/session');
    expect(code).toBe('c1');
    expect(url).not.toContain(verifier);
    expect(createHash('sha256').update(verifier).digest('base64url')).toBe(url.split('app=')[1]);
  });

  it('exchanges once when the address arrives twice', async () => {
    mockOpen.mockResolvedValue({ type: 'success', url: 'ruentis://signed-in?code=c2' });
    const { api, calls } = server();
    const address = (await openSignIn(api, '/x'))!;
    expect(await Promise.all([finishSignIn(api, address), finishSignIn(api, address)])).toEqual([user, user]);
    expect(calls).toHaveLength(1);
  });

  it('ignores a code when no sign-in was started here, or it was for another server', async () => {
    const { api, calls } = server();
    expect(await finishSignIn(api, 'ruentis://signed-in?code=planted')).toBeNull();
    mockOpen.mockResolvedValue({ type: 'dismiss' });
    expect(await openSignIn(new ApiClient('https://other.test'), '/x')).toBeNull();
    expect(await finishSignIn(api, 'ruentis://signed-in?code=c3')).toBeNull();
    expect(calls).toHaveLength(0);
  });

  it('finishes when the person switched apps in between and the browser comes back later', async () => {
    mockOpen.mockResolvedValue({ type: 'dismiss' });
    const { api } = server();
    expect(await openSignIn(api, '/x')).toBeNull();
    expect(await finishSignIn(api, 'ruentis://signed-in?code=c4')).toEqual(user);
  });

  it('says why it failed, each time', async () => {
    mockOpen.mockResolvedValue({ type: 'success', url: 'ruentis://signed-in?error=external_sign_in_cancelled' });
    const { api, calls } = server();
    for (let i = 0; i < 2; i++) {
      const address = (await openSignIn(api, '/x'))!;
      await expect(finishSignIn(api, address)).rejects.toMatchObject({ code: 'external_sign_in_cancelled' });
    }
    expect(calls).toHaveLength(0);
  });

  it('opens the pages of the server without sharing the browser session', async () => {
    mockOpen.mockResolvedValue({ type: 'cancel' });
    await openServerPage(server().api, '/register');
    expect(mockOpen).toHaveBeenCalledWith('https://chat.test/register?app=1', 'ruentis://sign-in', { preferEphemeralSession: true });
  });
});

describe('links that open the app', () => {
  it('hands a finished sign-in to the session and opens no screen', () => {
    const seen: string[] = [];
    const off = onArrived((address) => seen.push(address));
    expect(redirectSystemPath({ path: 'ruentis://signed-in?code=c', initial: false })).toBeNull();
    off();
    expect(seen).toEqual(['ruentis://signed-in?code=c']);
    expect(takeArrived()).toBeNull();
  });

  it('keeps it for the start when the app was closed', () => {
    expect(redirectSystemPath({ path: 'ruentis://signed-in?code=d', initial: true })).toBe('/');
    expect(takeArrived()).toBe('ruentis://signed-in?code=d');
    expect(takeArrived()).toBeNull();
  });

  it('leaves other links alone', () => {
    expect(redirectSystemPath({ path: 'ruentis://sign-in', initial: false })).toBeNull();
    expect(redirectSystemPath({ path: 'ruentis://settings', initial: false })).toBe('ruentis://settings');
    expect(takeArrived()).toBeNull();
  });
});
