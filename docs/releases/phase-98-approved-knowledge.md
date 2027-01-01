# Phase 98: Approved knowledge

Owners and administrators choose what AI answers may be based on: questions with their answers, web pages and documents. AI assistants that
may use it read it from Ruentis before they answer.
See [ADR-089](../ADR.md#adr-089-withdrawn-knowledge-is-deleted-and-every-answer-asks-again) for the decisions.

## What is new

**Organization → Settings → Approved knowledge:**

| Kind | What you enter | How it stays up to date |
| --- | --- | --- |
| Question | The question and its answer | You change it |
| Web page | The address of a public page, for example a help article | Ruentis reads it again every day, or at once with **Read again** |
| Document | A text, Markdown or Word file (.docx) up to 5 MB | You replace it with a newer file |

- **Show text** shows what was understood of a page or document. Menus, scripts and pictures are left out.
- **Withdraw** deletes a source with its text. The next answer is made without it.
- **Assistants:** an [AI assistant](../bots.md#ai-assistants) gets the knowledge only when **It may read the approved knowledge** is ticked for
  it. Nobody has it after the upgrade.
- An organization can have 200 sources with up to 100,000 characters each. Adding, changing and withdrawing are in the audit log.

Add only what customers may read too: an assistant may repeat it.

## When a page cannot be read

| What happens | Effect |
| --- | --- |
| The website says the page does not exist, or there is no text on it any more, or too much | It is out of use at once, and its text is deleted |
| The website is down, slow or refuses | The last text is used for up to 7 days; Ruentis tries again every hour |

The list says so. When the page can be read again, it is used again. Nobody is notified.

## API

- `/api/v1/organizations/{id}/knowledge` (owners and administrators): `GET` the list, `GET …/{sourceId}` the text, `POST …/questions`, `…/pages`
  and `…/documents` (field `file`), `PUT …/{sourceId}`, `POST …/{sourceId}/file`, `POST …/{sourceId}/check`, `DELETE …/{sourceId}`.
- For an assistant: `GET /api/v1/bot/knowledge` lists what it may use now, `GET /api/v1/bot/knowledge/{sourceId}` has the text, and for pages the
  `link`. Ask before each answer and forget what is no longer listed.
- Bots have `ai.knowledge`. `GET /api/v1/bot` has `knowledge`.

New error codes begin with `knowledge_`; an assistant without permission gets 403 `bot_without_knowledge`.

## Upgrading

The migration `ApprovedKnowledge` adds the table `knowledge_sources` and a column to `bots`. The server opens connections to the web pages
people add. As for webhooks, these must be public and use HTTPS, unless `Integrations:AllowPrivateNetworks` is on.

## Known limits

- PDF files cannot be read. Save them as Word or text.
- Pages that need signing in, or that show their text only with scripts, cannot be read.
- When a website leads a removed page to another page, that page's text is used instead. Look at **Show text** after moving help articles.
- An assistant is a program outside Ruentis. It gets nothing more of a withdrawn source, but Ruentis cannot make it forget what it already read.
- The help for support agents (Phase 97) does not use the knowledge yet. Drafts with sources follow in Phase 99.
- There are no settings for this in the mobile app.
