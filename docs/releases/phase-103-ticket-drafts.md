# Phase 103: Ticket drafts and updates

AI can draft the Zendesk ticket of a support case, and agents can send updates to it. Nothing reaches Zendesk until an agent approves it.
This builds on the [Zendesk connection](phase-86-ticketing.md). See [ADR-093](../ADR.md#adr-093-an-agent-approves-every-change-to-a-ticket) for the decisions.

> **Not yet used with a real Zendesk account or a real AI provider.** It is tested against simulations written from their documentation.

## Drafting with AI

1. An owner allows AI in support cases under **Organization → Settings → AI assistants** ([Phase 97](phase-97-support-help.md)), and an administrator connects Zendesk.
2. In a case, choose **Create ticket**, then **Draft with AI**. It fills in the subject, a category and a summary with what the colleagues need.
3. Check and change the text, then choose **Create ticket**. That is the approval.

The draft uses the messages of the case and its tags, never the internal notes. It is not saved. Without AI, everything works by hand as before.
The category is optional and is written into the ticket's text.

## Updating a ticket

**Update ticket** adds a text to the ticket as an internal comment, with the agent's name and a link to the case. **Draft with AI** writes only what is new since the
ticket was created, linked or last updated from here. Nothing else in the ticket changes, and closed tickets take no updates.

## When Zendesk does not answer

- Cases come in and are answered as usual.
- An approved ticket or update is kept and tried again for one day, at growing intervals. The case shows why it waits and who approved it, with
  **Try again now** and **Discard**.
- The support desk shows **Open ticket actions** with everything that waits or has failed, in the cases the person may read. Choosing an entry opens its case, also a resolved
  one or while another chat fills the desk. The cases in **Topics** open the same way now. The list disappears when there is nothing.
- Nothing arrives twice. Each update ends with a reference such as `Ref. 0190…`, and Ruentis looks for it in the ticket before it repeats an update.
- If Zendesk refuses the content, nothing is kept and the agent can correct the text.

Until now, a ticket was refused when Zendesk could not even be signed in to. It is kept and repeated now.

## Who may do it

Whoever may answer the case, as with creating tickets. The audit log says who approved a ticket or an update, and who discarded one, without the text.

## API

| Endpoint | What it does |
| --- | --- |
| `POST /api/v1/support/conversations/{id}/ticket/suggestion` | A draft by AI: `{ "language": "en" }` gives `subject`, `category`, `summary`, `partial`. For a case with a ticket, an update without subject and category |
| `POST …/ticket` | Also takes `category`, at most 60 characters |
| `POST …/ticket/update` | Send an update: `{ "text": "…" }` |
| `POST …/ticket/update/retry`, `DELETE …/ticket/update` | Try again now; discard |
| `GET /api/v1/organizations/{id}/support/ticket-actions` | What was approved and has not arrived yet |

New fields in the case's ticket: `canUpdate`, `update`, `approvedBy`, `updateSentAtUtc`. New error codes: `ticket_category_invalid`, `ticket_missing`, `ticket_closed`, `ticket_update_exists`.

## Upgrading

The migration `TicketUpdates` adds the table `ticket_updates` and a column to `external_tickets`. There are no new settings, and the Zendesk scopes stay the same.

## Known limits

- On the web, not in the mobile app.
- An update cannot change the ticket's status, priority or tags, and sends no files.
- Ruentis searches the newest 100 comments for a reference.
- AI can miss or misunderstand something. That is why an agent reads every draft.
