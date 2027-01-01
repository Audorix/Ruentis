# Phase 94: Correcting, approving and finding transcripts

What the AI wrote of a voice note or a long recording can now be corrected and approved by people. Search finds approved
texts. It works on the web and in the mobile app.
See [ADR-085](../ADR.md#adr-085-people-correct-and-approve-transcripts-and-only-approved-ones-are-found) for the decisions.

## Who may correct and approve

| Conversation | Who |
| --- | --- |
| All | Whoever sent the recording |
| Groups and channels | Also their owners and administrators: the same people who may delete other people's messages |
| Support conversations | Also everybody who can answer there |

Visitors of a website cannot. In archived channels nobody can. There is no separate permission or setting, and the
provider is not needed: it also works after speech to text was switched off.

## Using it

- **Correct** under the text opens it for editing. In the mobile app this is on the screen of the transcript.
- A long recording keeps its times and speakers: each line has its own field, and its time plays the recording from
  there. Emptying a line removes it.
- **Save** keeps the correction. **Save and approve** also says that the text is right. **Approve** does that without a
  correction, and **Take approval back** undoes it.
- The label above the text says whether it was written by AI, corrected or approved. The transcript of a long recording
  also says by whom and when.
- If somebody else changed the text in the meantime, nothing is overwritten: the app says so, and what was typed stays on
  the screen.

## What happens to the text

- A correction replaces the text for everybody. **The earlier text is not kept**, because a correction may remove
  something that should not be there. The recording itself stays as it is.
- Any correction ends an approval, unless it is saved with **Save and approve**.
- Asking for the text again does not replace what people wrote.

## Search

- Approved texts are found like messages, with the same rules: only in conversations the person can read, from the point
  they joined, and never in deleted messages.
- A result shows up to two places where the words were said, with the time in the recording.
- Texts nobody approved are not found. Taking an approval back removes the text from search within seconds.
- Of a message with very long recordings, the first 250,000 characters are searched. A recording of four hours usually has
  fewer.

## API

- `PUT /api/v1/attachments/{id}/transcript` with `{ revision, text }` for a voice note, or `{ revision, lines }` for a long
  recording: the texts of all its lines, in their order. `approve: true` also approves it.
- `PUT /api/v1/attachments/{id}/transcript/approval` with `{ revision, approved }`.
- `GET /api/v1/attachments/{id}/transcript` also has `review`: `revision`, `canCorrect`, `corrected` and `approved`, the last
  two with `by` and `at`.
- `GET /api/v1/conversations/{id}/transcription` also has `canCorrect`: the caller may correct everybody's recordings there.
- Attachments of messages also have `transcriptRevision` and `transcriptStatus` (`corrected` or `approved`).
- Search results also have `spoken`: `attachmentId`, `start` in seconds (null for voice notes) and `text`.

New error codes: `transcript_changed` (409), `transcript_invalid`, `transcript_too_long`.

## Upgrading

The migration `TranscriptCorrections` adds the columns `revision`, `corrected_by_user_id`, `corrected_at_utc`,
`approved_by_user_id` and `approved_at_utc` to `attachment_transcripts`. Existing texts are not approved, so search does not
find them until somebody approves them. The search index needs no rebuild. The mobile app needs a new build.

## Also fixed

On the web, a text that was ready appeared only for the person who had asked for it; others had to reload the page. Now it
appears for everybody at once, like corrections and approvals.

## Known limits

- Times and speakers cannot be changed, and lines cannot be added, joined or split.
- Only the last correction is recorded, not a history of them.
- Conversation exports do not contain transcripts.
- A search result opens the message, not the place in the recording.
