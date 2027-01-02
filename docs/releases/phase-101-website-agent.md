# Phase 101: AI assistant in website chats, checked by the team

An AI assistant receives visitors of a website chat, asks for the details your team needs, and hands over the case with a short summary. From then on
it proposes answers from your [approved knowledge](phase-98-approved-knowledge.md). A visitor gets one only when somebody of your team has released it.
See [ADR-092](../ADR.md#adr-092-nothing-an-ai-wrote-reaches-a-visitor-unchecked) for the decisions.

## Turning it on

1. An owner allows it under **Organization → Settings → AI assistants → AI assistant in website chats**. It is off at first: what visitors write goes
   to the provider while they wait, without anybody asking for it.
2. An administrator chooses **AI assistant, checked by your team** under **Who answers first** in the settings of a website chat, with a name and up to
   five questions.

There is one assistant for each organization. Its name and questions are the same in all website chats that use it.

## What a visitor sees

- The chat says before the first message that an AI assistant asks first and that the team checks its answers. Each of its messages is labelled
  **AI assistant**.
- It asks the questions word for word as they were written, one at a time, never twice, and leaves out what the visitor has said already.
- **Talk to a person** is always there, until a person has taken over. Asking for a person in a message does the same.

## What the team sees

- When the questions are answered, the case waits like any other, with the summary as an internal note.
- At the end of the conversation is the **Proposed answer** with its sources. **Send as the assistant** sends it, also after changing it. **Discard** throws it
  away. Each new message of the visitor brings a new proposal, which replaces the one before.
- A released answer counts as the team's reply, for the response time and for the email to a visitor who has left. The audit log says who released it
  and whether it was changed.
- Whoever writes to the customer takes over for good. Taking the case while the assistant still asks ends it too; taking it later does not.
- Without an answer in the approved knowledge, the assistant says so, and what was missing.

## When something does not work

If the provider does not answer, the monthly limit is used up, or the owner switches the assistant off, people have the case as if there were no
assistant. When a source is withdrawn, answers based on it that still wait are deleted.

## API

- `PUT /api/v1/organizations/{id}/ai/assistants/website-agent` `{ "allowed": true }` (owners).
- `GET /api/v1/organizations/{id}/widgets/assistants` also lists `ruentis:agent` with its `questions`. It is chosen with
  `{ "assistant": { "id": "ruentis:agent", "name": "Nora", "questions": ["…"] } }` when saving a widget.
- `/api/v1/support/conversations/{id}/proposal`: `GET` the proposed answer, `POST …/{answerId}/approve` `{ "text": "…" }`, `DELETE …/{answerId}`.
- New fields: `assistantProposes` on support cases, `assistantSupervised` on the visitor's case and the widget's configuration.

New error codes: `website_agent_questions_limit`, `website_agent_question_too_long`, `website_agent_answer_gone`.

## Upgrading

The migration `WebsiteAgents` adds the tables `website_agents` and `proposed_answers`, and a column each to `conversations` and `ai_settings`.
It is off until an owner allows it.

## Known limits

- The questions are in the language they were written in, not in the visitor's.
- Answers can be released on the web, not in the mobile app.
- No proposals after 30 messages of a visitor in one conversation (`Widgets:AssistantAnswersPerConversation`).
- The AI decides which questions are answered already. It can leave one out by mistake.
- Tried with a simulated provider, not yet with a real one.
