# Bots

A bot is an account for a program: a help desk that answers questions, a reminder, a link to another system. It reads and writes only in the
conversations it was added to. People always see the label **Bot** next to its name, or **AI** for an [AI assistant](#ai-assistants).

Ruentis brings no bots of its own. You run the program, or somebody runs it for you. For a system that should only post, a
[secret address of a channel](incoming-messages.md) is simpler.

## Set it up

Owners and administrators of the organization do this. Creating the bot is also its approval.

1. Open the organization, **Settings**, and go to **Bots and AI assistants**.
2. Enter a name. It cannot be changed later. Say in the description what the bot does and who runs it.
3. Choose what is allowed:
   - **Managers of groups and channels may add it.** Otherwise only administrators of the organization can, in the groups and channels they
     manage.
   - **Members may have a direct chat with it.**
4. Choose **Create bot** and copy the key. It is shown only once. Give it to the program and nobody else.

An organization can have 20 bots, AI assistants included.

## Add it to a conversation

- **Channel:** open its details page. Under the members, choose the bot and **Add bot**.
- **Group of the organization:** choose **Details** in the group, then the bot and **Add bot**.
- **Direct chat:** choose **New conversation**, then the organization. Bots are in the list of people.

A bot cannot be in personal groups, temporary private chats or website chats. For website chats there are
[assistants](modules.md#assistants-for-the-website-chat). It never manages a group or channel.

## AI assistants

When an AI writes the messages of a bot, tick **An AI writes its messages**. Two things change:

- Everywhere, also in exports and in the mobile app, its name has the label **AI** instead of **Bot**.
- It works only in the places an administrator chose. At first there are none.

| Place | What choosing it allows |
|---|---|
| All channels of a workspace | It may be added to them, also to ones created later |
| Single channels | It may be added to them. You can choose the channels you manage |
| Groups of the organization | It may be added to groups |
| Support | It reads all support cases and writes internal notes for the team. It cannot write to customers |

**It may read the approved knowledge** lets it base answers on the questions, web pages and documents chosen under
[Approved knowledge](releases/phase-98-approved-knowledge.md). It is off at first.

Choosing a channel or group does not add it there yet: whoever may add it does that, as described above. Support works at once. Direct
chats have their own switch, as for every bot.

Take a place away, and the assistant can neither read nor write there from that moment and leaves the groups and channels. A bot you already
have can become an AI assistant: choose **Change**. It then leaves every place you do not choose. It cannot become an ordinary bot again,
because its messages stay.

Ruentis cannot tell whether an AI is behind a bot. Whoever creates it has to say so.

## What it sees

- New messages from the moment it was added, with the names of their authors. Nothing from before.
- Names, types and sizes of files, not the files themselves.
- Not the messages of other bots, so that two bots cannot keep answering each other.
- Not whether a message was edited or deleted after the bot received it.

Whatever a bot reads leaves Ruentis: it goes to whoever runs the program. Add only bots you trust with the conversation.

## Stop it

| What | Effect |
|---|---|
| **Remove** it from a group or channel | It reads and sends nothing there from that moment. Added again, it starts anew. |
| **Pause** | It reads and sends nothing anywhere. New messages wait for it until you choose **Resume**. |
| Switch off direct chats | Existing ones stay readable. Neither side can write. |
| **New key** | The old key stops at once. Use this when a key got out. |
| **Withdraw** | It leaves all conversations for good. This cannot be undone. |

Its earlier messages stay in every case and keep the label. The audit log of the organization records who created, changed, paused, resumed
or withdrew a bot, who added it to a conversation, and new keys. For an AI assistant it also has the places.

## For the program

Send the key in every request: `Authorization: Bearer rtbot_…`. It opens only these addresses.

| Request | What it does |
|---|---|
| `GET /api/v1/bot` | Name and organization, and whether it is paused |
| `GET /api/v1/bot/conversations` | Where it is now |
| `GET /api/v1/bot/messages?limit=50&wait=25` | Messages it has not confirmed, oldest first in each conversation. Up to 100; waits up to 25 seconds for a new one |
| `POST /api/v1/bot/conversations/{id}/messages` | Sends a message |
| `POST /api/v1/bot/conversations/{id}/confirm` | Says that everything up to `sequence` was handled |

An AI assistant with support also has these:

| Request | What it does |
|---|---|
| `GET /api/v1/bot/cases?status=open&limit=50` | Support cases, highest number first; `before` gets earlier ones |
| `GET /api/v1/bot/cases/{id}/messages` | The messages of a case, without internal notes |
| `POST /api/v1/bot/cases/{id}/notes` | Adds an internal note: `text`, and `clientNoteId` so that sending it again does not write two |

One with approved knowledge has these:

| Request | What it does |
|---|---|
| `GET /api/v1/bot/knowledge` | What it may use now: title, kind, when it changed, and `link` for a web page |
| `GET /api/v1/bot/knowledge/{id}` | The same with the `text` |

Ask for the list before each answer, and delete what is no longer in it: somebody withdrew it.

The program asks for messages, handles them, confirms them and asks again. Until it confirms, it gets the same messages again, also after a
restart, so none is lost. It needs no address of its own that Ruentis could call.

```python
import json, os, urllib.request

server, key = "https://chat.example.org", os.environ["BOT_KEY"]

def call(path, body=None):
    request = urllib.request.Request(f"{server}/api/v1/bot{path}", method="GET" if body is None else "POST",
        data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": f"Bearer {key}", "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=60) as answer:
        text = answer.read()
        return json.loads(text) if text else None

while True:
    for message in call("/messages?wait=25")["messages"]:
        conversation = f"/conversations/{message['conversationId']}"
        if message["mentionsBot"] or message["conversationType"] == "direct":
            call(f"{conversation}/messages", {
                "text": f"You wrote: {message['text']}",
                "replyToId": message["id"],
                "threadId": message["threadId"],
                "clientMessageId": f"answer-{message['id']}"})
        call(f"{conversation}/confirm", {"sequence": message["sequence"]})
```

When sending:

- `text` can use the same formatting as other messages, with at most 4000 characters.
- `clientMessageId` is your own name for the message. Sending the same one again does not post twice. Derive it from the message you answer,
  as above.
- `threadId` answers in a thread, `replyToId` quotes a message. Both are optional.
- `mentionUserIds` names people whose `@Name` is in the text. They must be in the conversation. `@everyone` stays plain text.

| Answer | Meaning |
|---|---|
| 401 | The key is wrong, was replaced, or the bot was withdrawn |
| 403 `bot_paused` | An administrator paused it. Try again later |
| 403 `bot_without_support` | Support was not chosen for it |
| 403 `bot_without_knowledge` | It may not read the approved knowledge |
| 404 `knowledge_not_found` | The source was withdrawn, or its web page is gone. Do not use it any more |
| 404 `conversation_not_found` | It is not in this conversation, or not any more |
| 409 `channel_archived` | The channel is archived |
| 429 | Too many messages or requests. Wait a minute |

The [API reference](api/README.md) has every field.

## For operators

- A bot sends 60 messages a minute; change it with `Integrations:BotMessagesPerMinute`. Requests count towards
  `Integrations:RequestsPerMinute` (300 per client address).
- A proxy in front must allow an answer to take 30 seconds. The usual 60 seconds are enough.
- The database keeps only a hash of the key.
