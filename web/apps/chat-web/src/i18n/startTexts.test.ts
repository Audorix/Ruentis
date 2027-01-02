/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import start from './locales/en.json';
import pages from './locales/pages/en.json';

/** The files the browser gets before anything is opened: main.tsx and what it imports, without `import()`. */
function startFiles(file: string, found = new Map<string, string>()): Map<string, string> {
  const path = ['', '.tsx', '.ts'].map((ending) => file + ending).find((name) => /\.tsx?$/.test(name) && readable(name));
  if (!path || found.has(path)) return found;
  const code = readFileSync(path, 'utf8');
  found.set(path, code);
  for (const [, types, from] of code.matchAll(/^(?:import|export)\s+(type\s)?(?:[^;'"]*?\sfrom\s+)?['"](\.[^'"]+)['"]/gm))
    if (!types) startFiles(resolve(dirname(path), from!), found);
  return found;
}

function readable(path: string): boolean {
  try {
    return readFileSync(path).length >= 0;
  } catch {
    return false;
  }
}

function keysOf(value: unknown, prefix: string): string[] {
  if (typeof value !== 'object' || value === null) return [prefix.replace(/_(zero|one|two|few|many|other)$/, '')];
  return Object.entries(value).flatMap(([key, child]) => keysOf(child, prefix ? `${prefix}.${key}` : key));
}

describe('texts of the up-front download', () => {
  // A text from `pages` shows its key instead when nothing has loaded that section yet.
  it('the chat and the frame around it use no text that only pages load', () => {
    const files = startFiles(resolve(import.meta.dirname, '../main.tsx'));
    expect(files.size).toBeGreaterThan(50);
    // Error codes are not named one by one in the code: they have their own check below.
    const later = keysOf(pages, '').filter((key) => !key.startsWith('errors.'));
    const missing = [...files].flatMap(([path, code]) =>
      [...code.matchAll(/['"`]([a-zA-Z]+\.[\w.]*)/g)].map(([, key]) => key!)
        .filter((key) => later.some((text) => text === key || (key.endsWith('.') && text.startsWith(key))))
        .map((key) => `${path.replace(/\\/g, '/').split('/src/')[1]}: ${key}`));
    expect(missing).toEqual([]);
  });

  // The chat shows an error by its code. Only errors of the settings pages may wait for `pages`.
  it('error texts that load later belong to pages', () => {
    const ofPages = /^(widget|webhook|service_account|incoming_address|file_store|file_move|imports?|domain|directory|organization_(sso|domain)|branding|(disable_)?automatic_enrollment|remove_organization_sso|bots?|recurring|ai_recording|ai_voice_notes|transcript|notes|support_help|support_report|website_agent|knowledge|ticket)_|^too_many_recurring$|^recurrence_invalid$/;
    expect(Object.keys(pages.errors).filter((code) => !ofPages.test(code.replace(/^webhooks_/, 'webhook_').replace(/^(service_account|incoming_address)(e?s)_/, '$1_')))).toEqual([]);
    expect(Object.keys(start.errors)).toContain('bot_unavailable');
  });

  it('no text is in both files', () => {
    const now = new Set(keysOf(start, ''));
    expect(keysOf(pages, '').filter((key) => now.has(key))).toEqual([]);
  });
});
