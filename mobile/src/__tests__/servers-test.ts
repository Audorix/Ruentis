import { ServerList, isSignedIn } from '../servers';

const mockSaved = new Map<string, string>();
jest.mock('expo-secure-store', () => ({
  getItem: (name: string) => mockSaved.get(name) ?? null,
  setItem: (name: string, value: string) => void mockSaved.set(name, value),
  deleteItemAsync: async (name: string) => void mockSaved.delete(name),
}));

const a = 'https://a.example.org';
const b = 'https://b.example.org';
const ana = { id: 'ana', email: 'ana@example.org', displayName: 'Ana' };
const memory = (text: string | null = null) => {
  const backing = { text, read: () => backing.text, write: (next: string) => void (backing.text = next) };
  return backing;
};
const addresses = (list: ServerList) => list.current().servers.map((s) => s.address);

describe('the list of servers (Phase 128)', () => {
  it('keeps the servers, who is signed in and which one is open', () => {
    const backing = memory();
    const list = new ServerList(backing);
    list.open(a);
    list.signedIn(a, ana);
    list.open(b);
    list.signedIn(b, { ...ana, id: 'other' });
    const next = new ServerList(backing);
    expect(next.current().current).toBe(b);
    expect(next.find(a)).toEqual({ address: a, person: { id: 'ana', email: 'ana@example.org', name: 'Ana' }, ended: false, used: true });
    next.open(a);
    expect(addresses(next)).toEqual([a, b]);
  });

  it('forgets an address nobody signed in on, but not one somebody signed out of', () => {
    const list = new ServerList(memory());
    list.open('https://typo.example.org');
    list.open(a);
    expect(addresses(list)).toEqual([a]);
    list.signedIn(a, ana);
    list.signedOut(a, false);
    list.open(b);
    expect(addresses(list)).toEqual([a, b]);
  });

  it('remembers whose session ended, for the messages that wait', () => {
    const list = new ServerList(memory());
    list.open(a);
    list.ended(a);
    expect(list.find(a)?.ended).toBe(false);
    list.signedIn(a, ana);
    list.ended(a);
    expect(list.find(a)).toMatchObject({ ended: true, person: { id: 'ana' } });
    expect(isSignedIn(list.find(a)!)).toBe(false);
    list.signedIn(a, ana);
    expect(isSignedIn(list.find(a)!)).toBe(true);
  });

  it('notes a sign-out until the server knows, also for a removed server', () => {
    const backing = memory();
    const list = new ServerList(backing);
    list.open(a);
    list.signedIn(a, ana);
    list.signedOut(a, true);
    list.remove(a);
    expect(new ServerList(backing).current()).toEqual({ current: null, servers: [], leaving: [a] });
    list.told(a);
    expect(list.current().leaving).toEqual([]);
    // Signing in again takes the note back: the next start must not end the new session.
    list.open(a);
    list.signedIn(a, ana);
    list.signedOut(a, true);
    list.signedIn(a, ana);
    expect(list.current().leaving).toEqual([]);
  });

  it('opens one the person is signed in on when the open one is removed', () => {
    const list = new ServerList(memory());
    for (const at of [a, b, 'https://c.example.org']) {
      list.open(at);
      list.signedIn(at, ana);
    }
    list.signedOut(a, false);
    list.remove('https://c.example.org');
    expect(list.current().current).toBe(b);
    list.remove(a);
    expect(list.current().current).toBe(b);
  });

  it('knows addresses that would share one sign-in on the phone', () => {
    const list = new ServerList(memory());
    list.open('https://a.example.org:8443');
    expect(list.sameName(a)).toBeNull();
    list.signedIn('https://a.example.org:8443', ana);
    expect(list.sameName(a)?.address).toBe('https://a.example.org:8443');
    expect(list.sameName('http://A.example.org/chat')).not.toBeNull();
    expect(list.sameName('https://a.example.org:8443')).toBeNull();
    expect(list.sameName(b)).toBeNull();
  });

  it('takes the one server of an older version along', () => {
    mockSaved.set('ruentis.server', a);
    mockSaved.set('ruentis.signout', a);
    let list!: ServerList;
    jest.isolateModules(() => {
      list = (require('../servers') as typeof import('../servers')).servers;
    });
    expect(list.current()).toEqual({ current: a, servers: [{ address: a, person: null, ended: false, used: true }], leaving: [a] });
    expect([...mockSaved.keys()]).toEqual(['ruentis.servers']);
  });

  it('starts empty when what was kept cannot be read', () => {
    expect(new ServerList(memory('{')).current().servers).toEqual([]);
    expect(new ServerList(memory(JSON.stringify({ current: b, servers: [{ address: a, used: true }] }))).current().current).toBe(a);
  });
});
