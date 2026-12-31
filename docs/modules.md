# Optional modules

A module adds something to a Ruentis server: pages in the administration, permissions, addresses, tables or work in the background.
It is a folder that the server's operator installs. Ruentis is complete without any, and nothing changes until you install one.

**A module is part of the server.** Its code can read everything the server can read, including messages. Install only modules you trust.
Nobody can install one through the web.

## Install a module

1. Create a folder for modules, for example `/opt/ruentis/modules`. Only you should be able to write in it.
2. Put the module's own folder into it. It contains a file `module.json`.
3. Set `Modules__Folder` to the folder for modules. With Docker Compose, create a `compose.modules.yaml`:

   ```yaml
   services:
     migrate:
       environment:
         Modules__Folder: /modules
       volumes:
         - /opt/ruentis/modules:/modules:ro
     api:
       environment:
         Modules__Folder: /modules
       volumes:
         - /opt/ruentis/modules:/modules:ro
   ```

   Add `-f compose.modules.yaml` to your usual `docker compose` command. Both services need it.
4. Make a backup, run the `migrate` command and restart the server. Docker Compose runs `migrate` by itself.
5. Look at **Admin → Overview → Modules**. Every module should say **Works**.

Settings of a module are named `Modules__Settings__<id>__<name>`. Its own documentation lists them.

To update a module, replace its folder and repeat steps 4 and 5. To remove it, delete its folder and restart. Its tables stay in the
database, so nothing is lost if you install it again.

## When a module does not work

The server keeps running, and so do the other modules. The overview says what is wrong, and the server's log has the details.

| The overview says | What to do |
|---|---|
| **Waiting**: its tables are not up to date | Run the `migrate` command. The module starts by itself within a minute. |
| **Waiting**: its tables could not be checked | Look in the log. The server tries again every 30 seconds. |
| **Switched off**: made for another version | Get the version of the module for your version of Ruentis. |
| **Switched off**: anything else | Look in the log, correct it and restart the server. |

A module that uses up memory, or stops the whole process on purpose, can still harm the server.

## Modules that use AI

A module can ask an AI provider questions, or let it find texts by their meaning. **Both are off until an owner of the organization
switches them on**, under **Organization → Settings → AI assistants** and **Search by meaning**. There, owners see:

- which modules use it, what for, and what is sent,
- the provider: their own, or the one of the installation if you offer it,
- a limit of tokens per month. Owners get an email at 80% and at 100%, and at the limit it stops until the next month.

These sections appear only when an installed module uses AI. The installation's own provider is set up under **Admin → Providers**.
Claude has no search by meaning; choose a service compatible with OpenAI, or Ollama, for that.

## Assistants for the website chat

A module can answer visitors of the [website chat](api/README.md#website-chat-widget) until a person takes over. **An owner chooses it for each chat**, under
**Organization → Website chat → Configure → Who answers first**, and gives it a name. The choice appears only when such a module is installed.

- Visitors always see that an automatic assistant answers, and can choose **Talk to a person** at any time.
- It stops for good when they do, when somebody of the team writes or takes the case, and when it cannot help.
- Until then the case waits for nobody and nobody is notified. Your team finds it in the support desk under **Assistant**.
- A case the assistant answered stays open until somebody closes it.

What it answers from, and whether it sends anything to an AI provider, is up to the module. Owners read this before they choose it.

## Who may use it

- **Permissions for the whole server** belong to installation administrators from the start. Give them to others under
  **Admin → Roles & permissions**, or take them away with **Deny**.
- **Permissions for an organization** belong to those who manage the organization. As soon as a role of the organization mentions one, the
  roles alone decide.

## Write a module

[`tests/Audorix.Ruentis.SampleModule`](../tests/Audorix.Ruentis.SampleModule) is a complete example with a table, two permissions, three
addresses, a page, a worker, an assistant that answers questions and one for the website chat. Its build output is a module folder you can install.

A module is a .NET library with one public class that inherits from `RuentisModule`. It refers to the project
[`Audorix.Ruentis.Modules`](../src/Api/Audorix.Ruentis.Modules) and to nothing else of Ruentis. The comments there describe every member.

```json
{ "id": "notes", "name": "Notes", "version": "1.0.0", "api": 1, "assembly": "Acme.Notes.dll" }
```

- **`id`** is part of addresses, permission keys, table names and the audit log. It never changes.
- **`api`** is the version of the interfaces. The server refuses other versions. Additions to the interfaces keep the number.

### Rules

- **Addresses** are below `/api/v1/modules/<id>`. They always need a signed-in person, and changes need the antiforgery token. Name
  a permission for each address, or ask `IModuleHost` about the organization. A sign-in alone says nothing about rights.
- **Tables** are named `module_<id>_…`. Read and change only your own; those of the server can change with every version. Support both
  SQLite and PostgreSQL. `UpdateDatabaseAsync` has to work when it is repeated.
- **Data of an organization** carries its id. The server does not delete it when the organization is deleted.
- **Work in the background** implements `IModuleWorker`. The server starts it again after an error. With several servers it runs on each
  of them. Hosted services are refused, because an error in one stops the server.
- **Work at chosen times** is a `ModuleTask` in `Tasks`, planned with `IModuleSchedule`: daily, weekly or monthly, in a time zone. Each run
  happens on one server only. Prepare for the same run coming twice, which can happen when a server stops in the middle.
- **Services** can be added, not replaced. `ValidateOnStart()` is refused for the same reason as hosted services.
- **The audit log** gets facts, never message texts, passwords or keys.

### AI

List what you use in `AiUses`, with a purpose in English and Spanish. Owners decide by this text, so say what is sent. Then ask with
`IModuleAi<YourModule>`:

- **`AskAsync`** sends instructions and a conversation, and returns one answer. The provider remembers nothing, so send the whole
  conversation each time. Keep every answer as you got it, with its `State`, and only add messages at the end.
- **An answer of a fixed form:** give an `AnswerSchema`. The server checks the answer before you get it.
- **Tools:** the model can ask you to use one. The server never does it by itself. Check the rights of the person each time, and take ids
  such as the organization's from your address, never from the model. If a call has a `Problem`, send that back as an error.
- **`EmbedAsync`** turns texts into vectors. Store them with their `Space`. When it changes, calculate them again.

Schemas may use `type`, `description`, `properties`, `required`, `additionalProperties` (always `false`), `items` and `enum`.

| Code of `ModuleAiException` | What it means |
|---|---|
| `ai_off`, `ai_not_offered`, `ai_not_configured`, `ai_limit_reached` | An owner or the operator has to act. |
| `ai_key_rejected`, `ai_request_rejected` | The key, the address or the model is wrong. An owner sees this in the settings. |
| `ai_provider_unavailable`, `ai_rate_limited` | Try again later. |
| `ai_declined` | The provider refused to answer. |
| `ai_response_invalid` | The answer was cut off or did not have the right form. Trying again can help. |

**Treat every answer as a stranger's text.** Messages and documents can contain instructions meant for the model. Show answers as
text, not as HTML, and ask a person before a tool changes or sends something.

### An assistant for the website chat

Set `WebsiteAssistant` to a description in English and Spanish, and a class that implements `IModuleWebsiteAssistant`. The server calls it for
every new message of a visitor and gives it the last messages and what the website signed about the customer.

- **Say only what every visitor may know.** Only `CustomerId` and `Details` are signed by the website. Anything a visitor writes can be untrue.
- **`Answer`** sends a text. **`HandOver`** lets people answer from now on, with a last text if you like. An empty answer, an error or more than
  90 seconds hands over too, so when in doubt, hand over.
- **`Language`** is that of the chat window: `en`, `es` or `ro`. More can follow, so answer in English for one you do not know.
- **The same question can come again** when a server stops in the middle. The visitor still gets one answer.
- Nobody of the team watches while it answers. Do not promise anything, and do not change anything a person should decide.

### Pages

The files of a page lie in the module's `web` folder: `.js`, `.css`, `.json`, `.svg`, `.png`, `.jpg`, `.webp` and `.woff2`. Only people who
may open one of the module's pages can load them. The browser loads nothing from other servers and runs no script written inside a page.

The script is a JavaScript module and may use any framework:

```js
export function mount(element, context) {
  context.get('/count').then((answer) => { element.textContent = answer.count; });
  return () => element.replaceChildren(); // Optional: when the person leaves.
}
```

| `context` | |
|---|---|
| `language` | `en` or `es`. The page is mounted again when it changes. |
| `get(path)` | Reads from the module's own addresses. |
| `send(method, path, body)` | `POST`, `PUT` or `DELETE` with the antiforgery token. |

Start your CSS classes with the module's id, so they do not change the rest of the administration.
