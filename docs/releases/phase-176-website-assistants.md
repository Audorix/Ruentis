# Phase 176: Website chat with customer details and an assistant

**Goal:** the team sees more about a customer who is signed in at the website, and an assistant can answer visitors until a person takes over.

See [the guide for owners and modules](../modules.md#assistants-for-the-website-chat), the
[identity tokens](../api/README.md#website-chat-widget) and ADR-077 in the [decisions](../ADR.md).

## Customer details

The token that a website signs for its customer can carry `details`, for example the plan or the number of seats. The team opens them in a
case under **Customer details**, together with the customer's id and email address at the website. Visitors who are not signed in have none.
The details come up to date whenever the page passes a new token.

## An assistant answers first

- **Off until an owner chooses it**, for each website chat, under **Organization → Website chat → Configure → Who answers first**. The choice
  appears only when an installed [module](../modules.md) has an assistant. **Ruentis brings none itself.**
- **Always labelled.** The visitor reads that an automatic assistant answers, not a person, and every answer carries that label.
- **People take over for good** when the visitor chooses **Talk to a person**, when somebody of the team writes or takes the case, and when
  the assistant gives up, fails, takes longer than 90 seconds or has answered 30 times.
- **Until then nobody is disturbed.** The case does not wait in the queue, counts in no figure for waiting or first replies, and sends no
  notification. The team finds it in the support desk under **Assistant** and can step in at any time.

## Also corrected

- A page that signed its visitor in and opened the chat at the same moment could show "Something went wrong".
- An unreadable signing secret, for example after restoring a backup without its keys, was a server error. It is now a clear message.
- The preview in the support inbox shows plain text instead of formatting characters.

## Upgrading

The migration `WebsiteAssistants` adds one table and a few columns. Nothing changes until you choose an assistant or sign details.
Webhooks: `from` of `case.message_added` can now also be `assistant`.

## Limits

- 12 details, names up to 40 and values up to 200 characters. More are left out.
- An assistant reads the last 30 messages with a text. It cannot see files or pictures; a message with only a file goes to people.
- A case the assistant answered stays open until somebody closes it.
- The mobile app has no **Assistant** list and no such label on a case. It shows the case as soon as people are asked for. Its new build
  is also needed so that it stays quiet while it is open.
- Emails to a support address always go to people.

## How it was checked

- `WebsiteAssistantTests` on SQLite and PostgreSQL: an assistant answers, a person asked for, somebody who writes or takes the case while it
  thinks, failures, a missing module, the details and who may see them, live messages without notification, the inbox and its counts.
- `WidgetRulesTests`: which details are kept.
- Web and mobile tests: the label, **Talk to a person**, the settings, the **Assistant** list, no pop-up, one session for each visitor.
- In the browser with the example module, on desktop and phone width, the chat window also in Spanish.

**Not checked:** an assistant that uses a real AI provider, and a real website with its own sign-in.
