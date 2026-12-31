import i18n, { initI18n, loadTextSections, supportedLanguages } from '../i18n/i18n';

/** Phase 178: visitors also get Romanian; the app itself does not have it. */
export const chatLanguages = [...supportedLanguages, 'ro'] as const;
export type ChatLanguage = (typeof chatLanguages)[number];

/** Maps a tag ("ro-MD", "ES") to a language of the chat window, or to English. */
export function toChatLanguage(tag: string | undefined): ChatLanguage {
  const base = tag?.toLowerCase().split('-')[0];
  return chatLanguages.find((language) => language === base) ?? 'en';
}

export async function initChatTexts(): Promise<void> {
  await initI18n();
  await loadTextSections('pages');
}

/** A text that is missing in the language is shown in English. */
export async function changeChatLanguage(tag: string): Promise<void> {
  const language = toChatLanguage(tag);
  if (language === 'ro' && !i18n.hasResourceBundle(language, 'translation'))
    i18n.addResourceBundle(language, 'translation', (await import('./locales/ro.json')).default);
  await i18n.changeLanguage(language);
  document.documentElement.lang = language;
}
