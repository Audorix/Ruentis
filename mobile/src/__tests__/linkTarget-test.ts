import { redirectSystemPath } from '../app/+native-intent';
import { linkTarget, openInside, placeHere } from '../linkTarget';
import { offeredPlace } from '../serverLink';
import { servers } from '../servers';

const mockPush = jest.fn();
jest.mock('expo-router', () => ({ router: { push: (to: unknown) => mockPush(to) } }));

const chat = '0199aaaa-0000-7000-8000-000000000001';
const message = '0199aaaa-0000-7000-8000-000000000002';
const place = `/conversations?id=${chat}&message=${message}`;
const link = (server: string, to?: string) => `https://ruentis.app/open/en#server=${encodeURIComponent(server)}${to ? `&to=${encodeURIComponent(to)}` : ''}`;
const user = { id: 'u1', email: 'ben@example.org', displayName: 'Ben' };
const opened = { pathname: '/conversations/[id]', params: { id: chat, messageId: message } };

describe('links to a page of a server (Phase 129)', () => {
  beforeAll(() => {
    for (const address of ['https://chat.example.com', 'https://host.example.com/team']) {
      servers.open(address);
      servers.signedIn(address, user);
    }
    servers.open('https://left.example.com');
  });
  beforeEach(() => mockPush.mockClear());

  it('opens messages, threads and invitations', () => {
    expect(linkTarget(place)).toEqual(opened);
    expect(linkTarget(`${place}&thread=${message}#x`)).toEqual({ pathname: '/conversations/[id]/thread/[messageId]', params: { id: chat, messageId: message } });
    expect(linkTarget('/organizations?show=invitations')).toEqual({ pathname: '/invitations' });
    expect(linkTarget('/channels?show=invitations')).toEqual({ pathname: '/invitations' });
  });

  it.each(['', '/settings', `/private?id=${chat}`, '/conversations?id=../../settings', '/conversations?id=%', '/conversations?id=c1', `//evil.example/conversations?id=${chat}`])(
    'opens nothing for %s',
    (to) => expect(linkTarget(to)).toBeNull(),
  );

  it('takes the page along to the question about the server', () => {
    expect(offeredPlace(link('https://new.example.com', place))).toBe(place);
    expect(redirectSystemPath({ path: link('https://new.example.com', place), initial: true })).toBe(
      `/connect?server=${encodeURIComponent('https://new.example.com')}&to=${encodeURIComponent(place)}`,
    );
  });

  it('knows pages of the servers somebody is signed in on', () => {
    expect(placeHere(`https://CHAT.example.com${place}`)).toEqual({ server: 'https://chat.example.com', target: opened });
    expect(placeHere(`https://host.example.com/team${place}`)).toEqual({ server: 'https://host.example.com/team', target: opened });
    for (const other of ['https://host.example.com', 'https://left.example.com', 'https://chat.example.com.evil.example', 'http://chat.example.com']) expect(placeHere(other + place)).toBeNull();
    expect(placeHere('https://chat.example.com/account')).toBeNull();
  });

  it('leaves every other link in a chat to the browser', () => {
    expect(openInside(`https://chat.example.com${place}`)).toBe(true);
    expect(openInside('https://example.org/')).toBe(false);
    expect(mockPush).not.toHaveBeenCalled();
    expect(openInside(link('https://new.example.com', place))).toBe(true);
    expect(mockPush).toHaveBeenCalledWith({ pathname: '/connect', params: { server: 'https://new.example.com', to: place } });
  });
});
