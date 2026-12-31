import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './embed.css';
import { EmbedApp } from './EmbedApp';
import { HostBridge, resolveParentOrigin } from './hostBridge';
import { changeChatLanguage, initChatTexts, toChatLanguage } from './languages';

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

await initChatTexts();

const search = new URLSearchParams(window.location.search);
const widgetId = search.get('widget') ?? '';
const parentOrigin = resolveParentOrigin(search);
const requested = search.get('lang');
// Phase 57: framed by the widget settings for the owner's test conversation.
const test = search.get('test') === '1';
const language = toChatLanguage(requested || navigator.language);
await changeChatLanguage(language);

const container = document.getElementById('root');
if (container && GUID.test(widgetId) && parentOrigin) {
  createRoot(container).render(
    <StrictMode>
      <EmbedApp widgetId={widgetId} parentOrigin={parentOrigin} language={language} languageExplicit={!!requested} bridge={new HostBridge(parentOrigin)} test={test} />
    </StrictMode>,
  );
}
