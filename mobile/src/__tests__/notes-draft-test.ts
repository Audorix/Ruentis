import type { MeetingNotesResponse } from '@contracts';
import { addItem, readDraft, startDraft } from '@/chat/notesDraft';
import { notesAddText, notesText } from '@/i18n';

const notes = {
  state: 'done', revision: 3, summary: [{ text: 'We open in Lisbon.', moments: [0.5] }], decisions: null, tasks: [{ text: 'Book the room.', moments: [3], who: 'B' }],
} as unknown as MeetingNotesResponse;

describe('correcting meeting notes', () => {
  it('sends what was typed with the revision the person saw, and leaves the shown notes alone', () => {
    let draft = startDraft(notes);
    draft.summary[0]!.text = 'We open in Lisbon in May.';
    draft = addItem(draft, 'tasks');
    draft.tasks[1]!.who = 'Carl';
    draft.tasks[1]!.text = 'Send the invitations';
    expect(readDraft(draft, true)).toEqual({
      revision: 3,
      share: true,
      summary: [{ text: 'We open in Lisbon in May.', moments: [0.5] }],
      decisions: [],
      tasks: [{ text: 'Book the room.', moments: [3], who: 'B' }, { text: 'Send the invitations', moments: [], who: 'Carl' }],
    });
    expect(notes.summary![0]!.text).toBe('We open in Lisbon.');
    expect(notes.tasks).toHaveLength(1);
  });

  it('has its texts in both languages', () => {
    expect(notesText('whoOf', { number: '2' }, 'en')).toBe('Who does action item 2');
    expect([notesText('title', {}, 'es'), notesAddText('tasks', 'es')]).toEqual(['Notas de la reunión', 'Añadir una tarea']);
  });
});
