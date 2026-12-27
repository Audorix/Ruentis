/**
 * The message format (Phase 19, ADR-033) without any rendering, shared by the web and mobile apps:
 * **bold**, *italic* / _italic_, ~~strike~~, `code`, fenced code blocks, "> " quotes, "- " / "1. "
 * lists, [text](url) and bare http(s) links, and @mentions. Only http, https and mailto addresses
 * become links.
 */

export interface RichTextMentions {
  /** Display names to highlight after "@" (the people the message mentions). */
  names: string[];
  everyone?: boolean;
  here?: boolean;
  /** Your own name: its mention gets an extra highlight. */
  self?: string;
}

export type Inline =
  | string
  | { kind: 'code'; text: string }
  | { kind: 'link'; href: string; children: Inline[] }
  | { kind: 'strong' | 'em' | 'del'; children: Inline[] }
  | { kind: 'mention'; name: string; self: boolean };

const safeHref = (url: string): string | null => {
  try {
    const parsed = new URL(url);
    return parsed.protocol === 'http:' || parsed.protocol === 'https:' || parsed.protocol === 'mailto:' ? parsed.href : null;
  } catch {
    return null;
  }
};

const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

type Rule = { re: RegExp; make: (m: RegExpExecArray, mentions: RichTextMentions | undefined) => Inline };

function rules(mentions: RichTextMentions | undefined): Rule[] {
  const list: Rule[] = [
    { re: /`([^`\n]+)`/y, make: (m) => ({ kind: 'code', text: m[1]! }) },
    {
      re: /\[([^\]\n]+)\]\(((?:https?:\/\/|mailto:)[^\s)]+)\)/y,
      make: (m, men) => {
        const href = safeHref(m[2]!);
        return href ? { kind: 'link', href, children: parseInline(m[1]!, men) } : m[0];
      },
    },
    {
      re: /(https?:\/\/[^\s<>"']*[^\s<>"'.,;:!?)\]])/y,
      make: (m) => {
        const href = safeHref(m[1]!);
        return href ? { kind: 'link', href, children: [m[1]!] } : m[1]!;
      },
    },
    { re: /(\*\*|__)(?=\S)([\s\S]+?)(?<=\S)\1/y, make: (m, men) => ({ kind: 'strong', children: parseInline(m[2]!, men) }) },
    { re: /~~(?=\S)([\s\S]+?)(?<=\S)~~/y, make: (m, men) => ({ kind: 'del', children: parseInline(m[1]!, men) }) },
    { re: /([*_])(?=\S)([\s\S]+?)(?<=\S)\1(?![\p{L}\p{N}*_])/uy, make: (m, men) => ({ kind: 'em', children: parseInline(m[2]!, men) }) },
  ];
  const names = [...(mentions?.names ?? [])].filter(Boolean).sort((a, b) => b.length - a.length);
  if (mentions?.everyone) names.push('everyone');
  if (mentions?.here) names.push('here');
  if (names.length > 0) {
    list.push({
      re: new RegExp(`@(${names.map(escape).join('|')})(?![\\p{L}\\p{N}_])`, 'uy'),
      make: (m, men) => ({ kind: 'mention', name: m[1]!, self: !!men?.self && m[1] === men.self }),
    });
  }
  return list;
}

/** Characters that may start a formatted span; others are copied as text. */
const starters = new Set(['`', '[', 'h', '*', '_', '~', '@']);

export function parseInline(text: string, mentions?: RichTextMentions): Inline[] {
  const active = rules(mentions);
  const out: Inline[] = [];
  let plain = '';
  let i = 0;
  const flush = () => {
    if (plain) out.push(plain);
    plain = '';
  };
  while (i < text.length) {
    const ch = text[i]!;
    // Emphasis needs a word boundary before it (so snake_case and 2*3*4 stay as they are).
    const before = i === 0 ? ' ' : text[i - 1]!;
    const boundary = !/[\p{L}\p{N}*_~]/u.test(before);
    let matched = false;
    if (starters.has(ch)) {
      for (const rule of active) {
        if ((ch === '*' || ch === '_' || ch === '~' || ch === '@') && !boundary) break;
        rule.re.lastIndex = i;
        const m = rule.re.exec(text);
        if (m) {
          flush();
          out.push(rule.make(m, mentions));
          i += m[0].length;
          matched = true;
          break;
        }
      }
    }
    if (!matched) {
      plain += ch;
      i++;
    }
  }
  flush();
  return out;
}

export type Block =
  | { kind: 'code'; text: string; language: string }
  | { kind: 'quote'; lines: string[] }
  | { kind: 'list'; ordered: boolean; items: string[] }
  | { kind: 'text'; lines: string[] };

const bullet = /^\s{0,3}[-*•]\s+(.*)$/;
const numbered = /^\s{0,3}\d{1,9}[.)]\s+(.*)$/;
const quote = /^\s{0,3}>\s?(.*)$/;

/*
 * Code fences follow CommonMark: a fence opens with three or more backticks (optionally followed by
 * a language) and closes on a line holding at least as many backticks and nothing else. A longer
 * fence lets a snippet contain lines that start with three backticks.
 */
const fenceOpen = /^(`{3,})(.*)$/;
const fenceClose = /^(`{3,})\s*$/;

/** The code fence this line opens (its backtick count and language), or null. */
export function codeFenceOpening(line: string): { length: number; language: string } | null {
  const match = fenceOpen.exec(line.trimStart());
  return match ? { length: match[1]!.length, language: match[2]!.trim().split(/\s+/, 1)[0] ?? '' } : null;
}

/** Whether this line closes a code fence that was opened with `length` backticks. */
export function closesCodeFence(line: string, length: number): boolean {
  const match = fenceClose.exec(line.trimStart());
  return !!match && match[1]!.length >= length;
}

/** The shortest backtick fence (at least three) that no line of `code` can close. */
export function codeFenceFor(code: string): string {
  const longest = Math.max(0, ...[...code.matchAll(/`{3,}/g)].map((match) => match[0].length));
  return '`'.repeat(Math.max(3, longest + 1));
}

export function parseBlocks(text: string): Block[] {
  const lines = text.split('\n');
  const blocks: Block[] = [];
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i]!;
    const fence = codeFenceOpening(line);
    if (fence) {
      const { language } = fence;
      const code: string[] = [];
      i++;
      while (i < lines.length && !closesCodeFence(lines[i]!, fence.length)) code.push(lines[i++]!);
      blocks.push({ kind: 'code', text: code.join('\n'), language: /^[\w+#.-]{1,32}$/.test(language) ? language.toLowerCase() : '' });
      continue;
    }
    const last = blocks.at(-1);
    let m: RegExpExecArray | null;
    if ((m = quote.exec(line))) {
      if (last?.kind === 'quote') last.lines.push(m[1]!);
      else blocks.push({ kind: 'quote', lines: [m[1]!] });
    } else if ((m = bullet.exec(line)) || (m = numbered.exec(line))) {
      const ordered = numbered.test(line) && !bullet.test(line);
      if (last?.kind === 'list' && last.ordered === ordered) last.items.push(m[1]!);
      else blocks.push({ kind: 'list', ordered, items: [m[1]!] });
    } else if (last?.kind === 'text') {
      last.lines.push(line);
    } else {
      blocks.push({ kind: 'text', lines: [line] });
    }
  }
  return blocks;
}

/** The addresses a message links to, in order and once each. */
export function linksIn(text: string): string[] {
  const found = new Set<string>();
  const walk = (parts: Inline[]) => {
    for (const part of parts) {
      if (typeof part === 'string' || !('children' in part)) continue;
      if (part.kind === 'link') found.add(part.href);
      walk(part.children);
    }
  };
  for (const block of parseBlocks(text)) {
    if (block.kind !== 'code') for (const line of block.kind === 'list' ? block.items : block.lines) walk(parseInline(line));
  }
  return [...found];
}

/** The text without formatting markers, for previews (matches the server's MessageText.ToPlain). */
export function toPlainText(text: string | null | undefined): string {
  if (!text) return '';
  let fence = 0; // backtick count of the open code fence; 0 outside code
  const out: string[] = [];
  for (const raw of text.split('\n')) {
    if (fence > 0 && closesCodeFence(raw, fence)) {
      fence = 0;
      continue;
    }
    const opening = fence === 0 ? codeFenceOpening(raw) : null;
    if (opening) {
      fence = opening.length;
      continue; // the fence line (and its language name) is not content
    }
    let line = raw;
    if (fence === 0) {
      line = line
        .replace(/^\s{0,3}>\s?/, '')
        .replace(/`([^`\n]+)`/g, '$1')
        .replace(/\[([^\]\n]+)\]\(((?:https?:\/\/|mailto:)[^\s)]+)\)/g, (_m, label: string, url: string) => (label === url ? url : `${label} (${url})`))
        .replace(/(\*\*|__)(?=\S)(.+?)(?<=\S)\1/g, '$2')
        .replace(/~~(?=\S)(.+?)(?<=\S)~~/g, '$1')
        .replace(/(?<![\p{L}\p{N}*_])([*_])(?=\S)(.+?)(?<=\S)\1(?![\p{L}\p{N}*_])/gu, '$2');
    }
    out.push(line);
  }
  return out.join('\n').trim();
}
