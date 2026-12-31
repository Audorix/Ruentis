# Messages that repeat

A message can be sent again and again, for example a reminder about the weekly report every Friday at 9:00.

## Set one up

1. Write the message in the conversation. Do not send it.
2. Open **Send later** (the clock) and choose **Repeat…**.
3. Choose every day, every week on certain days, or every month, then the time and the time zone.
4. Choose **Start repeating**.

It is sent in your name, like a message you write yourself. You can have 20 of them. Files and answers to a message cannot repeat, and
neither can messages in website chats.

## Change, pause or delete

Under **Activity → Scheduled**, below the messages that are sent once, is the list **Repeating**.

- **Pause** stops it. **Resume** goes on with the next time; what was missed is not sent.
- **History** shows the last 20 times, and why a message was not sent.
- **Delete** removes it with its history. Messages already sent stay.

The mobile app does not show repeating messages yet. They are sent all the same.

## Good to know

| | |
|---|---|
| **The clocks change** | 9:00 stays 9:00 in the time zone you chose. A time that is skipped that night moves to the first moment after it. A time that comes twice counts once. |
| **The 31st** | In shorter months it is the last day. |
| **The server was off** | Up to an hour late, the message is still sent. Later it is skipped. After a long break nothing is sent several times. |
| **You left the conversation**, or may no longer write there | It is paused, and the list says why. |
| **It fails three times in a row** | It is paused as well. |
| **Your account is disabled** | Nothing is sent. |
| **Your account is deleted** | Your repeating messages are deleted too. |

## For organizations

Every member may create repeating messages, guests may not. To limit it, open the organization's page and create a role under
**Organization roles and groups** that allows or denies **Create messages that repeat**. As soon as one role mentions it, the roles alone decide. Messages
that somebody may no longer create are paused at their next time.

## For operators

There is nothing to set up. With several servers, each run happens on one of them. How often they look for due messages is
[`Planning:DispatchInterval`](development/configuration.md). Modules can repeat work of their own: see [Optional modules](modules.md).
