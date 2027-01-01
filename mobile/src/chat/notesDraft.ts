import type { MeetingNotesResponse, NoteItem } from '@contracts';

/** Phase 95: meeting notes while somebody corrects them. */
export const notesLists = ['summary', 'decisions', 'tasks'] as const;
export type NotesList = (typeof notesLists)[number];

/** The items change in place while somebody types. */
export type NotesDraft = Record<NotesList, NoteItem[]> & {
  /** What the person saw when they began: the server refuses to overwrite anything newer. */
  revision: number;
};

export interface SaveNotes extends Record<NotesList, NoteItem[]> {
  revision: number;
  share: boolean;
}

const copy = (items: NoteItem[] | null): NoteItem[] => (items ?? []).map((item) => ({ ...item }));

export const startDraft = (notes: MeetingNotesResponse): NotesDraft => ({
  revision: notes.revision,
  summary: copy(notes.summary),
  decisions: copy(notes.decisions),
  tasks: copy(notes.tasks),
});

export const addItem = (draft: NotesDraft, list: NotesList): NotesDraft => ({ ...draft, [list]: [...draft[list], { text: '', moments: [] }] });

/** What is sent. The server leaves out items without a text. */
export const readDraft = (draft: NotesDraft, share: boolean): SaveNotes => ({
  revision: draft.revision,
  summary: draft.summary,
  decisions: draft.decisions,
  tasks: draft.tasks,
  share,
});
