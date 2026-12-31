import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { beforeAll, describe, expect, it } from 'vitest';
import i18n, { supportedLanguages } from '../i18n/i18n';
import start from '../i18n/locales/en.json';
import pages from '../i18n/locales/pages/en.json';
import { changeChatLanguage, initChatTexts, toChatLanguage } from './languages';
import ro from './locales/ro.json';

const texts = (value: unknown, prefix = ''): [string, string][] =>
  typeof value === 'object' && value !== null
    ? Object.entries(value).flatMap(([key, child]) => texts(child, prefix ? `${prefix}.${key}` : key))
    : [[prefix.replace(/_(one|few|other)$/, ''), String(value)]];

describe('languages of the chat window (Phase 178)', () => {
  beforeAll(initChatTexts);

  it('has every text of the chat window in Romanian, with the same places for names and numbers', () => {
    const places = (text: string) => [...text.matchAll(/{{(\w+)}}/g)].map((m) => m[1]).sort().join();
    const english = new Map(texts({ embed: pages.embed, format: start.format }).map(([key, text]) => [key, places(text)]));
    const romanian = texts(ro);
    for (const [key, text] of romanian) expect([key, places(text)]).toEqual([key, english.get(key)]);
    const have = new Set(romanian.map(([key]) => key));
    // The window also shows formatted messages, which use a few texts of the app.
    const shared = [...readFileSync(resolve(import.meta.dirname, '../shared/richText.tsx'), 'utf8').matchAll(/\bt\('([^']+)'/g)].map((m) => m[1]!);
    const needed = [...[...english.keys()].filter((key) => key.startsWith('embed.')), ...shared];
    expect(needed.filter((key) => !have.has(key))).toEqual([]);
    // Letters with a cedilla look alike but are wrong in Romanian.
    expect(JSON.stringify(ro)).not.toMatch(/[şţŞŢ]/);
  });

  it('maps regional tags, and takes English for a language it does not have', () => {
    expect(['ro-MD', 'RO', 'es-MX', 'fr', undefined].map(toChatLanguage)).toEqual(['ro', 'ro', 'es', 'en', 'en']);
  });

  it('changes to Romanian with its three plural forms, and is no language of the app', async () => {
    await changeChatLanguage('ro-RO');
    expect(document.documentElement.lang).toBe('ro');
    const unread = (count: number) => i18n.t('embed.openWithUnread', { count });
    expect([1, 2, 19, 20].map(unread)).toEqual([
      'Deschideți chatul, 1 mesaj necitit', 'Deschideți chatul, 2 mesaje necitite', 'Deschideți chatul, 19 mesaje necitite', 'Deschideți chatul, 20 de mesaje necitite',
    ]);
    expect(i18n.t('app.skipToContent')).toBe('Skip to main content');
    expect(supportedLanguages).toEqual(['en', 'es']);
    await changeChatLanguage('en');
    expect([document.documentElement.lang, i18n.t('embed.send')]).toEqual(['en', 'Send']);
  });
});
