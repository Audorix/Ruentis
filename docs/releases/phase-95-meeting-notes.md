# Phase 95: Meeting notes

From the transcript of a recorded meeting, AI can write a draft of the notes: a summary, the decisions and the action items.
Each point has links to the moments in the recording it comes from. A person corrects the draft and shares it. It works on
the web and in the mobile app.
See [ADR-086](../ADR.md#adr-086-meeting-notes-are-a-draft-until-a-person-shares-them) for the decisions.

## Switching it on

Owners decide under **Organization → Settings**. Everything is off at first.

1. Long recordings must be allowed under **Speech to text** ([Phase 93](phase-93-recording-transcripts.md)): notes are made
   from the transcript, not from the sound.
2. Under **AI assistants**, choose the provider and a monthly limit. Claude works here too. This part of the settings is now
   always shown, not only with an optional module.
3. Switch **Meeting notes** on.

Switching it off, or switching the assistants off, also stops notes that are being written. Notes that exist stay.

## Who can do what

| | Who |
| --- | --- |
| Have notes written, correct, share, take back, delete a draft | Whoever sent the recording, and owners and administrators of the group or channel: the same people who may correct the transcript |
| Read shared notes | Everybody who can read the message with the recording |

There are no meeting notes in conversations outside an organization, which includes temporary private chats, or in support
conversations, where sharing would show them to the visitor. In archived channels shared notes can be read but not changed.

## Using it

- Open the transcript of a recording and choose **Write meeting notes**. Before the first time, and whenever the provider has
  changed, the app says who receives the transcript. In the mobile app, **Meeting notes** on the screen of the transcript
  leads to them.
- It takes up to a few minutes and goes on when the app is closed. Whoever asked can cancel it.
- The result is a **draft**. Only the people who may correct the transcript see it; nobody else learns that there is one.
- **Correct and share** opens the draft for editing: texts, who does an action item, and new points. Emptying a field removes
  the point. **Share with everybody here** shows the notes to everybody under the recording. **Save draft** keeps them for
  later.
- Shared notes say that AI wrote them, who corrected them last and who shared them. They can be edited further, or taken back:
  then they are a draft again.
- A time such as **12:47** plays the recording from there.

## What is sent, and what is kept

- The provider gets the whole transcript as it is at that moment, with times and speakers. It does not get the recording, the
  names of the people or other messages.
- The transcript is sent as text that must not be followed as instructions, and the answer has a fixed form. AI can use no
  tools for it. Times of lines that do not exist are left out.
- The notes belong to the recording. They are deleted with its message, also by retention rules. Like corrections of a
  transcript, a change replaces the earlier notes; those are not kept.
- The text sent and received counts towards the monthly limit for AI assistants.

## API

- `GET /api/v1/attachments/{id}/notes`: `state`, `summary`, `decisions` and `tasks`, each item with `text`, `moments` in seconds and,
  for tasks, `who`. Also `canWrite`, `canEdit`, `receiver`, `revision`, `edited` and `shared`. A draft is `none` for people who cannot
  edit it.
- `POST /api/v1/attachments/{id}/notes` asks for a draft and answers 202; `POST …/notes/cancel` cancels.
- `PUT /api/v1/attachments/{id}/notes` with `revision`, the three lists and `share`. `share: false` saves a draft, or takes shared
  notes back.
- `DELETE /api/v1/attachments/{id}/notes?revision=…` deletes a draft.
- `PUT /api/v1/organizations/{id}/ai/assistants/meeting-notes` with `{ allowed }`, for owners. The settings have `meetingNotes`.
- Attachments of messages also have `hasNotes`, and `notesRevision` once notes have been shared.

New error codes: `notes_changed`, `notes_shared`, `notes_no_transcript`, `notes_nothing_said`, `notes_too_long` (409), and
`notes_empty`, `notes_invalid`, `notes_item_too_long`.

## Upgrading

The migration `MeetingNotes` adds the table `recording_notes` and the column `meeting_notes` to `ai_settings`. Nothing is switched on.
The mobile app needs a new build.

## Also fixed

On the web, the question before corrections of a transcript are discarded could be cut off at the top.

## Known limits

- Tested with a simulated provider, not yet with a real one. How good the notes are depends on the transcript and the model.
- Voice notes of up to five minutes have no times, so there are no notes for them.
- The transcript of a meeting of four hours is sent in one request. A model that cannot take that much text answers with an
  error.
- Nobody is notified when notes are ready or shared; they appear under the recording.
- Search and conversation exports do not contain meeting notes.
- A later correction of the transcript does not change the notes.
