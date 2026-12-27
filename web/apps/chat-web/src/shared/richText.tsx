import { Fragment, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { parseBlocks, parseInline, type Inline, type RichTextMentions } from './messageFormat';

export { codeFenceFor, toPlainText, type RichTextMentions } from './messageFormat';

/**
 * Phase 19 (ADR-033): message formatting. Messages store the Markdown-style text people type; this
 * renders what messageFormat.ts finds in it as React elements (never HTML strings): **bold**, *italic* / _italic_,
 * ~~strike~~, `code`, fenced code blocks, "> " quotes, "- " / "1. " lists, [text](url) and bare
 * http(s) links, and highlighted @mentions. Only http, https and mailto links are made clickable.
 */

/** One line's formatting as React elements. */
const inline = (text: string, mentions: RichTextMentions | undefined, prefix: string) => spans(parseInline(text, mentions), prefix);

function spans(parts: Inline[], prefix: string): ReactNode[] {
  return parts.map((part, i) => {
    if (typeof part === 'string') return part;
    const key = `${prefix}-${i}`;
    switch (part.kind) {
      case 'code':
        return <code key={key}>{part.text}</code>;
      case 'link':
        return (
          <a key={key} href={part.href} target="_blank" rel="noopener noreferrer nofollow">
            {spans(part.children, key)}
          </a>
        );
      case 'mention':
        return (
          <span key={key} className={`cx-mention${part.self ? ' is-self' : ''}`}>
            @{part.name}
          </span>
        );
      case 'strong':
        return <strong key={key}>{spans(part.children, key)}</strong>;
      case 'del':
        return <del key={key}>{spans(part.children, key)}</del>;
      default:
        return <em key={key}>{spans(part.children, key)}</em>;
    }
  });
}

function lines(lines: string[], mentions: RichTextMentions | undefined, key: string): ReactNode {
  return lines.map((line, i) => (
    <Fragment key={`${key}-${i}`}>
      {i > 0 && <br />}
      {inline(line, mentions, `${key}-${i}`)}
    </Fragment>
  ));
}

/** Renders message text with formatting; safe for any input (no HTML is interpreted). */
export function RichText({ text, mentions, className }: { text: string; mentions?: RichTextMentions | undefined; className?: string }) {
  const { t } = useTranslation();
  const blocks = parseBlocks(text);
  return (
    <div className={`cx-rich${className ? ` ${className}` : ''}`}>
      {blocks.map((block, b) => {
        const key = `b${b}`;
        switch (block.kind) {
          case 'code':
            return <CodeBlock key={key} text={block.text} language={block.language} languageLabel={block.language === 'text' || !block.language ? t('format.plainText') : block.language}
              copyLabel={t('format.copyCode')} copiedLabel={t('format.copiedCode')} failedLabel={t('format.copyFailed')} />;
          case 'quote':
            return <blockquote key={key} className="cx-rich-quote">{lines(block.lines, mentions, key)}</blockquote>;
          case 'list': {
            const items = block.items.map((item, i) => <li key={`${key}-${i}`}>{inline(item, mentions, `${key}-${i}`)}</li>);
            return block.ordered ? <ol key={key}>{items}</ol> : <ul key={key}>{items}</ul>;
          }
          default:
            return <p key={key}>{lines(block.lines, mentions, key)}</p>;
        }
      })}
    </div>
  );
}

/** Copies text to the clipboard; returns whether it worked. */
export async function copyText(text: string): Promise<boolean> {
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch {
    // Refused (permission, or a page without clipboard access): try the older copy command below.
  }
  try {
    const box = document.createElement('textarea');
    box.value = text;
    box.setAttribute('readonly', '');
    box.style.position = 'fixed';
    box.style.opacity = '0';
    document.body.append(box);
    box.select();
    const copied = document.execCommand('copy');
    box.remove();
    return copied;
  } catch {
    return false;
  }
}

function CodeBlock({ text, language, languageLabel, copyLabel, copiedLabel, failedLabel }:
  { text: string; language: string; languageLabel: string; copyLabel: string; copiedLabel: string; failedLabel: string }) {
  const [state, setState] = useState<'idle' | 'copied' | 'failed'>('idle');
  const copy = async () => {
    const copied = await copyText(text);
    setState(copied ? 'copied' : 'failed');
    window.setTimeout(() => setState('idle'), copied ? 1800 : 4000);
  };
  const label = state === 'copied' ? copiedLabel : state === 'failed' ? failedLabel : copyLabel;
  return (
    <div className="cx-code-block" data-language={language || undefined}>
      <div className="cx-code-header">
        <span className="cx-code-language">{languageLabel}</span>
        <button type="button" className={`cx-code-copy${state === 'failed' ? ' is-failed' : ''}`} onClick={() => void copy()} aria-label={label} aria-live="polite">
          {label}
        </button>
      </div>
      <pre><code>{highlightCode(text, language)}</code></pre>
    </div>
  );
}

type CodeToken = { text: string; kind: 'comment' | 'string' | 'number' | 'keyword' | 'literal' | 'property' | 'punctuation' | null };

const commonKeywords = new Set('as async await break case catch class const continue default delete do else export extends false finally for from function if import in interface let new null of package private protected public return static super switch this throw try typeof var void while with yield'.split(' '));
const languageKeywords: Record<string, Set<string>> = {
  bash: new Set('case do done elif else esac fi for function if in select then until while'.split(' ')),
  c: new Set('auto break case char const continue default do double else enum extern float for goto if int long register return short signed sizeof static struct switch typedef union unsigned void volatile while'.split(' ')),
  cpp: new Set('alignas auto bool break case char class const constexpr continue default delete do double else enum explicit extern false float for if int long namespace new nullptr private protected public return short signed sizeof static struct switch template this throw true try typedef typename union unsigned using virtual void volatile while'.split(' ')),
  csharp: new Set('abstract as async await bool break byte case catch char class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if int interface internal is lock long namespace new null object override params private protected public readonly ref return sbyte sealed short sizeof static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while'.split(' ')),
  java: new Set('abstract boolean break byte case catch char class const continue default do double else enum extends final finally float for if implements import instanceof int interface long native new package private protected public return short static strictfp super switch synchronized this throw throws transient try void volatile while'.split(' ')),
  javascript: commonKeywords,
  typescript: new Set([...commonKeywords, 'any', 'boolean', 'implements', 'keyof', 'never', 'number', 'readonly', 'string', 'type', 'unknown']),
  json: new Set(['true', 'false', 'null']),
  python: new Set('and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield'.split(' ')),
  powershell: new Set('begin break catch class continue data do dynamicparam else elseif end exit filter finally for foreach from function if in param process return switch throw trap try until using while'.split(' ')),
  sql: new Set('add all alter as asc begin between by case cast check column commit constraint create cross current_date current_timestamp database delete desc distinct drop else end except exists foreign from full group having in index inner insert into is join key left like limit not null offset on or order outer primary references right rollback row select set table then top transaction union unique update values when where with'.split(' ')),
  yaml: new Set(['true', 'false', 'null', 'yes', 'no', 'on', 'off']),
};

/** A small, safe tokenizer for common snippets; unknown languages remain plain text. */
function highlightCode(text: string, language: string): ReactNode {
  const supported = new Set(['bash', 'c', 'cpp', 'csharp', 'css', 'html', 'java', 'javascript', 'json', 'powershell', 'python', 'sql', 'typescript', 'xml', 'yaml']);
  if (!supported.has(language)) return text;

  const hashComments = ['bash', 'python', 'powershell', 'yaml'].includes(language);
  const sqlComments = language === 'sql';
  const slashComments = ['c', 'cpp', 'csharp', 'java', 'javascript', 'typescript', 'css'].includes(language);
  const source = hashComments
    ? /(\s+|#.*$|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`|\b\d+(?:\.\d+)?\b|[\p{L}_$][\p{L}\p{N}_$-]*|[^\s])/gmu
    : sqlComments
      ? /(\s+|--.*$|\/\*[\s\S]*?\*\/|"(?:\\.|[^"\\])*"|'(?:''|\\.|[^'\\])*'|\b\d+(?:\.\d+)?\b|[\p{L}_$][\p{L}\p{N}_$]*|[^\s])/gimu
      : slashComments
        ? /(\s+|\/\/.*$|\/\*[\s\S]*?\*\/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`|\b\d+(?:\.\d+)?\b|[\p{L}_$][\p{L}\p{N}_$]*|[^\s])/gmu
        : /(\s+|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`|\b\d+(?:\.\d+)?\b|[\p{L}_$][\p{L}\p{N}_$]*|[^\s])/gmu;
  const tokens: CodeToken[] = [];
  let match: RegExpExecArray | null;
  while ((match = source.exec(text))) {
    const value = match[0];
    let kind: CodeToken['kind'] | null = null;
    if ((hashComments && value.startsWith('#')) || (sqlComments && (value.startsWith('--') || value.startsWith('/*'))) || (slashComments && (value.startsWith('//') || value.startsWith('/*')))) kind = 'comment';
    else if (/^["'`]/.test(value)) kind = 'string';
    else if (/^\d/.test(value)) kind = 'number';
    else if (/^[\p{L}_$]/u.test(value)) {
      const lower = value.toLowerCase();
      const keywords = languageKeywords[language] ?? commonKeywords;
      const next = text.slice(source.lastIndex).match(/^\s*:/)?.[0];
      if (language === 'json' && next) kind = 'property';
      else if (['true', 'false', 'null', 'undefined', 'none'].includes(lower)) kind = 'literal';
      else if (keywords.has(language === 'sql' || language === 'yaml' ? lower : value)) kind = 'keyword';
    } else if (/^[{}()[\].,;:]/.test(value)) kind = 'punctuation';
    if (kind) tokens.push({ text: value, kind });
    else if (/^[{}()[\].,;:]+$/.test(value)) tokens.push({ text: value, kind: 'punctuation' });
    else tokens.push({ text: value, kind: null });
  }
  return tokens.map((token, index) => token.kind ? <span key={index} className={`cx-code-${token.kind}`}>{token.text}</span> : token.text);
}
