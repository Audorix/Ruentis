# Phase 99: Answers with sources

AI can answer a customer's question from the [approved knowledge](phase-98-approved-knowledge.md) and from nothing else. The agent sees what the
answer is based on, or that there is no answer. Test questions show whether answers got better or worse after a change.
See [ADR-090](../ADR.md#adr-090-an-answer-needs-a-quote-that-the-server-finds) for the decisions.

## Answers in support cases

- **Answer from approved knowledge** is a new choice next to **Draft a reply**, in the support desk and in the mobile app. It appears when there
  is approved knowledge and an owner allowed [help in support cases](phase-97-support-help.md).
- Below the draft are its **sources**, each with the words it relies on. Links to web pages are added to the reply, for the customer.
- **Not in the approved knowledge** says what the customer asked that no source answers.
- **No answer found in the approved knowledge** is shown when nothing fits. Nothing is made up instead.
- As before, the draft goes to the agent only. It is not saved, and it is written without the internal notes.

What Ruentis checks before it shows an answer:

| Check | Otherwise |
| --- | --- |
| At least one quote is in its source word for word | No answer |
| Every link in the text is in the approved knowledge | No answer |
| No source that was sent has been withdrawn in the meantime | An error; ask again |

## Test questions

**Organization → Settings → Approved knowledge → Test the answers**, for owners and administrators:

1. Add questions as customers ask them, and what the answer has to say. Leave that empty when there should be no answer.
2. **Ask all questions.** They are answered one after the other in the background, like a customer's. The AI then compares each answer with what
   you expect.
3. Change the knowledge or the model and ask again. Each question shows its result, and the one before when it is different.

An organization can have 50 test questions. The last 10 runs are kept. When a source is withdrawn, the earlier test answers that name it are
deleted.

## What is sent

To the organization's provider for AI assistants, and counted toward the monthly limit:

- **For an answer:** the messages of the case, without internal notes and subject, and the approved knowledge: all of it up to 60,000 characters.
  If there is more, the AI first gets the titles and says what to look for; then Ruentis sends the parts that fit best.
- **For a test question:** the question and the knowledge, then the question, the expected answer and the answer.

## API

- `POST /api/v1/support/conversations/{id}/help` takes the `kind` `answer`. The answer has `sources` (`kind`, `title`, `link`, `quote`) and
  `missing`; `text` is empty when there is no answer. `GET` has `answers`: whether there is approved knowledge.
- `/api/v1/organizations/{id}/knowledge/tests`: `GET` the questions and runs, `POST`, `PUT …/{questionId}` and `DELETE …/{questionId}` a question,
  `POST …/runs` asks them all, `GET …/runs/{runId}` has the results, `POST …/runs/{runId}/cancel` stops a run.

New error codes: `knowledge_none`, `knowledge_changed`, `knowledge_question_required`, `knowledge_question_too_long`, `knowledge_test_limit`,
`knowledge_test_empty`, `knowledge_test_running`.

## Upgrading

The migration `AnswersWithSources` adds the tables `knowledge_test_questions`, `knowledge_test_runs` and `knowledge_test_results`. The mobile app
needs a new build.

## Known limits

- A quote proves that the source says these words, not that the answer understood them correctly. Read the answer before you send it.
- The AI also judges the test answers, and can be wrong. The expected and the given answer are shown together so that you can check.
- The same question can get a slightly different answer each time. One changed result is no proof; look at several questions or ask again.
- With a large knowledge, a part that matters can be missed. Clear titles help.
- Tried with a simulated provider, not yet with a real one.
