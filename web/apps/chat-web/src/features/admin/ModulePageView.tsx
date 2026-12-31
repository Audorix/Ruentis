import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FormAlert } from '../../shared/components/Field';
import { apiUrl } from '../../shared/api/httpClient';
import { loader, moduleContext, type ModulePage } from './modules';
import { Loading } from './ui';

/** A page of an installed module: its script fills an empty element. An error in it stays inside this page. */
export function ModulePageView({ page }: { page: ModulePage }) {
  const { t, i18n } = useTranslation();
  const place = useRef<HTMLDivElement>(null);
  const [state, setState] = useState<'loading' | 'shown' | 'failed'>('loading');
  const [attempt, setAttempt] = useState(0);
  const { module, script, style } = page;
  const language = i18n.language;

  useEffect(() => {
    let left = false;
    let clean: void | (() => void);
    const element = document.createElement('div');
    place.current!.append(element);
    const sheet = style ? Object.assign(document.createElement('link'), { rel: 'stylesheet', href: apiUrl(style) }) : null;
    if (sheet) document.head.append(sheet);
    setState('loading');
    // A browser remembers a script that did not load, so another try needs another address.
    loader.load(apiUrl(script) + (attempt ? `&again=${attempt}` : '')).then((loaded) => {
      if (left) return;
      clean = loaded.mount(element, moduleContext(module, language));
      setState('shown');
    }).catch((error: unknown) => {
      console.error(`The page of the module ${module} failed.`, error);
      if (!left) setState('failed');
    });
    return () => {
      left = true;
      try {
        if (typeof clean === 'function') clean();
      } catch (error) {
        console.error(`The page of the module ${module} failed while closing.`, error);
      }
      element.remove();
      sheet?.remove();
    };
  }, [module, script, style, language, attempt]);

  return (
    <section aria-label={page.title}>
      {state === 'loading' && <Loading />}
      {state === 'failed' && (
        <FormAlert tone="danger">
          {t('admin.modules.pageFailed')}{' '}
          <button type="button" className="btn btn-sm" onClick={() => setAttempt((n) => n + 1)}>{t('admin.modules.tryAgain')}</button>
        </FormAlert>
      )}
      <div ref={place} hidden={state === 'failed'} />
    </section>
  );
}
