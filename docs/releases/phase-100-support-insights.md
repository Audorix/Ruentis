# Phase 100: Topics of support cases

What are customers writing about, and is it getting more? AI names a topic for each support case, when somebody asks. Ruentis counts the cases and
compares them with the period before. A report has only cases its reader may see.
See [ADR-091](../ADR.md#adr-091-the-ai-names-topics-the-server-counts-them) for the decisions.

## Turning it on

An owner allows it under **Organization → Settings → AI assistants → Topics of support cases**. It is off at first, and separate from
[help in support cases](phase-97-support-help.md): here the beginning of many cases is sent at once.

## Making a report

**Topics** in the support inbox, for everyone in support:

1. Choose the last 7, 30 or 90 days, then **Find topics**. Below the button is who gets the cases.
2. The report is made in the background. You can go on working, or stop it and keep nothing.
3. Each topic shows how many cases it has, whether that is more or fewer than in the period before, what it is about in one sentence, and its
   newest cases.
4. **Add as a tag** puts the topic on its cases as a tag. Only people who manage all cases can do that. Nothing is tagged by itself.

Each person has one report per organization. A new one replaces it. It is deleted after 30 days.

## Who sees what

- Agents, owners and administrators get a report of all cases; other people in support get one of the cases they take part in.
- This is checked again whenever the report is read. Somebody who may see fewer cases than before also gets smaller numbers.
- The sentence about a topic is written from several cases. It disappears when one case of the report was deleted or may not be seen any more.
- Nobody else sees your report, not even the owner.

## What is sent

To the organization's provider for AI assistants, and counted toward the monthly limit: the subject, the tags and what the customer wrote first, up to
800 characters for each case, for the period and the one before. Internal notes, answers, names and email addresses from the case are not
sent; what customers wrote in their message is. Test conversations are left out.

## API

`/api/v1/organizations/{id}/support/report`: `GET` the report (`state` is `running`, `done` or `stopped`), `POST` `{ "days": 30, "language": "en" }`
starts one, `DELETE` stops or deletes it, and `POST …/tags` `{ "topic": "late delivery" }` adds a topic as a tag.
Owners allow it with `PUT /api/v1/organizations/{id}/ai/assistants/support-reports`.

New error codes: `support_report_running`, `support_report_empty`, `support_report_not_found`.

## Upgrading

The migration `SupportReports` adds the tables `support_reports`, `support_report_cases` and `support_report_topics`, and a column to `ai_settings`.
It is off until an owner allows it.

## Also fixed

For a moment after the last question, a run of [test questions](phase-99-answers-with-sources.md) could look stopped although it was finished.

## Known limits

- The AI can put a case under the wrong topic, and two reports of the same cases can name topics differently. The comparison with the period before
  is always made with the same names, in one report.
- Up to 500 cases, the newest. If there are more in both periods together, the report says so and has no comparison.
- Only the beginning of a case counts. What comes up later is not noticed.
- Not in the mobile app.
- Tried with a simulated provider, not yet with a real one.
