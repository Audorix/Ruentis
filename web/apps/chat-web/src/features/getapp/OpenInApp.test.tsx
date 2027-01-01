import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { initI18n, loadTextSections } from '../../i18n/i18n';
import { appLink } from './appLink';
import { OpenInApp } from './OpenInApp';

const phone = 'Mozilla/5.0 (Linux; Android 15; Pixel 9) Chrome/140 Mobile';
const message = '/conversations?id=c1&message=m1';

/** The link led to `arrived`; the page shows `now`. */
function open(now: string, { arrived = now, agent = phone, secure = true } = {}) {
  vi.stubGlobal('isSecureContext', secure);
  vi.spyOn(navigator, 'userAgent', 'get').mockReturnValue(agent);
  Object.defineProperty(performance, 'getEntriesByType', { configurable: true, value: () => [{ name: new URL(arrived, window.location.origin).href }] });
  window.history.replaceState(null, '', now);
  return render(<OpenInApp />);
}
const offer = () => screen.queryByRole('link', { name: 'Open in the app' });

describe('Opening a link in the app (Phase 129)', () => {
  beforeAll(async () => {
    await initI18n();
    await loadTextSections('pages');
  });
  beforeEach(() => window.localStorage.clear());
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    Reflect.deleteProperty(performance, 'getEntriesByType');
  });

  it.each([message, '/organizations?show=invitations', '/channels?show=invitations'])('offers the app for %s', (place) => {
    open(place);
    expect(offer()).toHaveAttribute('href', appLink(window.location.origin, 'en', place));
    expect(new URL(offer()!.getAttribute('href')!).hash).toContain(`&to=${encodeURIComponent(place)}`);
  });

  it('offers it on the sign-in page too', () => {
    open(`/sign-in?returnUrl=${encodeURIComponent(message)}`, { arrived: message });
    expect(offer()).toHaveAttribute('href', appLink(window.location.origin, 'en', message));
  });

  it('stays away elsewhere', () => {
    const cases: [string, Parameters<typeof open>[1]?][] = [
      [message, { agent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/140' }],
      [message, { secure: false }],
      // Another chat opened in the browser, and pages the app is not offered for.
      ['/conversations?id=c2', { arrived: message }],
      ['/conversations'],
      ['/account'],
      ['/sign-in'],
    ];
    for (const [now, options] of cases) {
      const { unmount } = open(now, options);
      expect(offer()).toBeNull();
      unmount();
    }
  });

  it('does not ask again after "Stay in the browser"', () => {
    const { unmount } = open(message);
    fireEvent.click(screen.getByRole('button', { name: 'Stay in the browser' }));
    expect(offer()).toBeNull();
    unmount();
    open(message);
    expect(offer()).toBeNull();
  });
});
