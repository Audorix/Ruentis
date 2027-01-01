import { redirectSystemPath } from '../app/+native-intent';
import config from '../../app.config';
import { offeredServer, shownServer, usableServer } from '../serverLink';

const link = (server: string) => `https://ruentis.app/open/en#server=${encodeURIComponent(server)}`;

describe("links with a server's address (Phase 127)", () => {
  it('reads the address from the web link and from the app’s own scheme', () => {
    expect(offeredServer(link('https://chat.example.com'))).toBe('https://chat.example.com');
    expect(offeredServer('https://ruentis.app/open#server=chat.example.com%3A8443')).toBe('https://chat.example.com:8443');
    expect(offeredServer('ruentis://open/es?x=1#a=b&server=https%3A%2F%2Fchat.example.com%2Fteam%2F')).toBe('https://chat.example.com/team');
  });

  it.each([
    'https://ruentis.app/open/en',
    'https://ruentis.app/open/en#server=',
    'https://ruentis.app/open/en#server=%E0%A4%A',
    // Before the # the website would learn it: such links are not made.
    'https://ruentis.app/open/en?server=https%3A%2F%2Fchat.example.com',
    'https://ruentis.app/opening#server=https%3A%2F%2Fchat.example.com',
    'https://ruentis.app.example.com/open#server=https%3A%2F%2Fchat.example.com',
    link('javascript:alert(1)'),
    link('https://chat.example.com@other.example'),
    // A Cyrillic "а" looks like a Latin one.
    link('https://ch\u0430t.example.com'),
  ])('takes no address from %s', (address) => {
    expect(offeredServer(address)).toBeNull();
  });

  it('opens the page that asks, and nothing else', () => {
    const page = '/connect?server=https%3A%2F%2Fchat.example.com';
    expect(redirectSystemPath({ path: link('https://chat.example.com'), initial: true })).toBe(page);
    expect(redirectSystemPath({ path: link('https://chat.example.com'), initial: false })).toBe(page);
    expect(redirectSystemPath({ path: 'https://ruentis.app/open', initial: true })).toBe('/');
    expect(redirectSystemPath({ path: 'https://ruentis.app/open', initial: false })).toBeNull();
  });

  it('shows the address as people know it, and that it is unprotected', () => {
    expect(shownServer('https://chat.example.com')).toBe('chat.example.com');
    expect(shownServer('http://10.0.2.2:5080')).toBe('http://10.0.2.2:5080');
    expect(usableServer('https://xn--cht-7cd.example.com')).toBe('https://xn--cht-7cd.example.com');
  });

  it('is registered with Android and iPhones for these links only', () => {
    expect(config.ios?.associatedDomains).toEqual(['applinks:ruentis.app']);
    expect(config.android?.intentFilters).toEqual([
      expect.objectContaining({ autoVerify: true, data: [{ scheme: 'https', host: 'ruentis.app', path: '/open' }, { scheme: 'https', host: 'ruentis.app', pathPrefix: '/open/' }] }),
    ]);
  });
});
