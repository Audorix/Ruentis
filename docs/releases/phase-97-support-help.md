# Phase 97: Help for support agents

People who answer support cases can have AI write a summary of the case, draft a reply or draft a handoff note. They read the text, change
it and decide what to do with it. Nothing goes to the customer by itself.
See [ADR-088](../ADR.md#adr-088-support-drafts-go-to-whoever-asked-and-nowhere-else) for the decisions.

## What is new

- **Support desk, above the field for replies and notes:** **Summarize the case**, **Draft a reply** and **Draft a handoff note**. The draft
  appears there. **Put in the reply** or **Put in an internal note** places it below what is already written; sending is a separate step.
- **Transferring a case:** the handoff note can be drafted in the same dialog.
- **Mobile app:** **Help from AI** in a case has the same three choices.
- **Language:** a summary and a handoff note are in the language of the agent's app, a reply in the language the customer wrote in last.
- **Who receives the case:** each agent is told once, and again when the provider changes.
- **Off at first:** an owner switches it on under **Organization → Settings → AI assistants → Help in support cases**, after connecting a
  provider. Switching it off works at once, also for a page that is already open. Both are in the audit log.

## What is sent

Only when an agent asks, and only to the organization's provider for AI assistants:

| | Messages | File names and the text of voice notes | Internal notes and subject |
| --- | --- | --- | --- |
| Summary, handoff note | Yes | Yes | Yes |
| Reply | Yes | Yes | No |

A reply is written without the internal notes so that nothing internal finds its way to the customer. Deleted messages and the content of
files are never sent, nor are names, email addresses or other details about the customer that are not in the messages themselves.

Ruentis does not save the draft. It counts toward the monthly limit for AI assistants.

## API

- `PUT /api/v1/organizations/{id}/ai/assistants/support-help` with `{ allowed }` (owners). `GET …/ai/assistants` has `supportHelp`.
- `GET /api/v1/support/conversations/{id}/help` says whether drafts are possible (`reason` is an error code or `null`) and who would receive
  the case.
- `POST` to the same address with `{ kind, language }` returns `{ text, partial }`. `kind` is `summary`, `reply` or `handoff`. The answer
  can take up to a minute.

New error code: `support_help_nothing` (409), when the case has no messages.

## Upgrading

The migration `SupportHelp` adds one column to `ai_settings`. The supplied web container waits long enough for the answer. **If your own
proxy gives up on `/api` after less than 60 seconds**, allow more for `/api/v1/support/conversations/{id}/help`. The mobile app needs a new
build.

## Known limits

- Drafts can be wrong or leave something out. The screen says so, but cannot check it.
- The AI knows only the case, not your help articles or price lists. Approved knowledge follows in Phase 98.
- Of a very long case only the newest 500 messages, or about 60,000 characters, are used. The draft then says so.
- Tried with a simulated provider, not yet with a real one.
