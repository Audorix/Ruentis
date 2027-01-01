# Phase 93: Long recordings and videos as text

People can have a long audio file, or the sound of a video, turned into text. The text has times, and a tap on a time
plays the recording from there. It works on the web and in the mobile app, for everybody who can read the message.
See [ADR-084](../ADR.md#adr-084-long-recordings-are-cut-on-the-server-and-sent-in-parts) for the decisions.

> **Not tried with a real provider yet.** This phase was tested with a simulated one. The checks to make are at the end
> of this page.

## Switching it on

It is off in every organization, also where [voice notes](phase-92-voice-note-transcripts.md) are allowed. An owner opens
**Settings** → **Speech to text** → **Long recordings and videos** and chooses **Allow long recordings**. The app reminds
them that in many countries everybody who can be heard must agree first. Administrators see the setting but cannot change
it. The change is written to the audit log.

Each of the two can be on without the other:

| File | Needs |
| --- | --- |
| Audio up to five minutes and 25 MB | **Voice notes in chats** |
| Longer or larger audio, up to four hours | **Long recordings and videos** |
| Videos of any length, up to four hours | **Long recordings and videos** |

## Using it

- Under the recording or video there is **Turn into text**. The first time, the app says who receives it and asks.
- The app shows how much is done, in percent. Whoever asked can cancel, and may close the chat meanwhile.
- **Show transcript** then opens the text. On the web it is under the recording; in the mobile app it has its own screen.
- Choosing a time plays the recording from there. While it plays, the current line is marked.
- If the provider tells speakers apart, each line says who speaks: speaker A, B and so on. These are not names.
- If it fails, anybody can try again within 24 hours, and it goes on where it stopped.

## What the provider decides

| Provider and model | Times | Speakers |
| --- | --- | --- |
| Tells when something was said (OpenAI's `whisper-1`, many servers of your own) | Exact, lines of up to about 15 seconds | No |
| Also tells who spoke (OpenAI's `gpt-4o-transcribe-diarize`; any model with "diari" in its name) | Exact | Yes |
| Only text (OpenAI's `gpt-transcribe`) | One line for about every 30 seconds | No |

OpenAI says it will switch off `whisper-1` and `gpt-4o-transcribe-diarize` on February 26, 2027. After that, its remaining
model gives a line for about every 30 seconds.

Long recordings are sent in parts of ten minutes. Speakers are told apart within a part only: speaker A of part 1 can be
another person than speaker A of part 2. The app says so.

## Which files work

- Audio: WebM, Ogg, MP4/M4A, MP3 and WAV. Video: MP4, MOV and WebM.
- The server takes the sound out of the file and cuts it, mostly in pauses. It needs no other program for this.
- Videos of some cameras have uncompressed sound in a MOV file. These cannot be read, and the app says so.
- While it works, the server keeps a copy of the file in its temporary folder. It needs that much free space.

## Who receives what

| Content | Receiver |
| --- | --- |
| The sound of a recording or video somebody asks for | The provider chosen by the organization, in parts, under a neutral name |
| The picture of a video, its name, other files | Nobody |
| Personal chats and temporary private chats | Nobody; the function is not there |

## Limits and cost

- The minutes count towards the organization's monthly limit for speech. A recording is not begun when fewer minutes are
  left than it is long.
- What is done is not sent again after an interruption or a second try. One exception: with a provider that tells
  speakers apart, the first 30 seconds of a longer recording are sent twice.
- Voice notes and try-outs go first. Several long recordings of an organization take turns of five minutes.

## Access and deletion

The same as for voice notes: the text has the access of the message and goes with it. Switching long recordings off
cancels what waits or runs; texts that exist stay. The part that was done before a recording failed or was cancelled is
deleted after 24 hours.

## API

- `PUT /api/v1/organizations/{id}/ai/speech/recordings` with `{ allowed }`, owners only. The settings have `recordings`.
- `GET /api/v1/conversations/{id}/transcription` also has `recordings`; `available` is for voice notes.
- `GET /api/v1/attachments/{id}/transcript` also has `progress` (percent) and, when done, `lines` with `start`, `end`,
  `text`, `speaker` and `section`. Times are in seconds.
- Attachments of messages have `hasTranscript`. The text of a long recording is not in the message, to keep chats light.

New error codes: `ai_voice_notes_off`, `ai_recording_over_limit`, `ai_recording_too_long`, `ai_recording_no_sound`.

## Upgrading

The migration `RecordingTranscripts` adds the columns `ai_settings.recordings`, `ai_jobs.progress` and
`attachment_transcripts.lines`. Nothing is sent until an owner allows it and somebody asks. The mobile app needs a new
build; older ones do not show these texts.

## Known limits

- Correcting and searching the text came with [Phase 94](phase-94-transcript-corrections.md).
- Conversation exports do not contain it.
- The size of a file is still limited by the installation's upload limit.
- Speakers have letters, not names.

## To check with real providers

1. A meeting of an hour with each kind of model in the table above: times, speakers and the words at the cuts.
2. Does a part of ten minutes come back in time, also from a server of your own?
3. Videos from an iPhone, an Android phone and a screen recording.
4. Going to a line on an iPhone and an Android phone.
