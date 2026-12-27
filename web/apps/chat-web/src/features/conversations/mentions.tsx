import { useCallback, useId, useMemo, useRef, useState, type KeyboardEvent, type ReactNode, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { Avatar } from '../../shared/components/Avatar';
import { insertMention, matchingCandidates, mentionQuery, type MentionCandidate, type MentionQuery } from '../../shared/mentionRules';
import { useSelectionAfterRender } from '../../shared/useSelectionAfterRender';

export { mentionCandidates, type MentionCandidate } from '../../shared/mentionRules';

/** Phase 17: @mentions in the composer (ADR-031). */

/**
 * Suggests people after "@" in a textarea. Picking one inserts "@Name " and remembers who it was,
 * so {@link MentionAutocomplete.mentionIds} can send their ids with the message (only for names
 * still in the text).
 */
export interface MentionAutocomplete {
  /** Call from the textarea's change handler with the new value and caret. */
  onInput: (value: string, caret: number) => void;
  /** Call first in the textarea's key handler; true when the key was used by the suggestions. */
  onKeyDown: (event: KeyboardEvent<HTMLTextAreaElement>) => boolean;
  inputProps: Record<string, string | boolean | undefined>;
  menu: ReactNode;
  mentionIds: (body: string) => string[];
  reset: () => void;
}

export function useMentionAutocomplete(
  candidates: MentionCandidate[],
  value: string,
  setValue: (value: string) => void,
  textarea: RefObject<HTMLTextAreaElement | null>,
): MentionAutocomplete {
  const { t } = useTranslation();
  const listId = useId();
  const [query, setQuery] = useState<MentionQuery | null>(null);
  const [active, setActive] = useState(0);
  const chosen = useRef(new Map<string, string>());
  const select = useSelectionAfterRender(textarea);

  const matches = useMemo(() => (query ? matchingCandidates(candidates, query) : []), [candidates, query]);

  const onInput = useCallback((text: string, caret: number) => {
    setQuery(mentionQuery(text, caret));
    setActive(0);
  }, []);

  const pick = useCallback(
    (candidate: MentionCandidate) => {
      if (!query) return;
      const next = insertMention(value, query, candidate);
      if (candidate.kind === 'user') chosen.current.set(candidate.label, candidate.id);
      setValue(next.text);
      setQuery(null);
      select(next.caret);
    },
    [query, value, setValue, select],
  );

  const open = matches.length > 0;

  const onKeyDown = useCallback(
    (event: KeyboardEvent<HTMLTextAreaElement>) => {
      if (!open) return false;
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault();
        setActive((i) => (i + (event.key === 'ArrowDown' ? 1 : matches.length - 1)) % matches.length);
        return true;
      }
      if ((event.key === 'Enter' || event.key === 'Tab') && !event.shiftKey) {
        event.preventDefault();
        pick(matches[Math.min(active, matches.length - 1)]!);
        return true;
      }
      if (event.key === 'Escape') {
        event.preventDefault();
        setQuery(null);
        return true;
      }
      return false;
    },
    [open, matches, active, pick],
  );

  const mentionIds = useCallback(
    (body: string) => [...new Set([...chosen.current].filter(([label]) => body.includes(`@${label}`)).map(([, id]) => id))],
    [],
  );

  const reset = useCallback(() => {
    chosen.current.clear();
    setQuery(null);
  }, []);

  const optionId = (i: number) => `${listId}-${i}`;
  const menu = open ? (
    <ul id={listId} className="cx-mention-menu list-unstyled" role="listbox" aria-label={t('mentions.suggestions')}>
      {matches.map((c, i) => (
        <li
          key={c.id}
          id={optionId(i)}
          role="option"
          aria-selected={i === active}
          className={`cx-mention-option${i === active ? ' is-active' : ''}`}
          onMouseDown={(e) => {
            e.preventDefault(); // keep the focus in the textarea
            pick(c);
          }}
          onMouseEnter={() => setActive(i)}
        >
          {c.user ? <Avatar user={c.user} size="sm" /> : <span className="cx-mention-at" aria-hidden="true">@</span>}
          <span className="text-truncate">
            {c.kind === 'user' ? c.label : `@${c.label}`}
            {c.kind !== 'user' && <span className="cx-meta"> — {t(`mentions.${c.kind}Hint`)}</span>}
          </span>
        </li>
      ))}
    </ul>
  ) : null;

  return {
    onInput,
    onKeyDown,
    inputProps: {
      role: 'combobox',
      'aria-autocomplete': 'list',
      'aria-expanded': open,
      'aria-controls': open ? listId : undefined,
      'aria-activedescendant': open ? optionId(Math.min(active, matches.length - 1)) : undefined,
    },
    menu,
    mentionIds,
    reset,
  };
}
