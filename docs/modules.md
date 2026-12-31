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

## Who may use it

- **Permissions for the whole server** belong to installation administrators from the start. Give them to others under
  **Admin → Roles & permissions**, or take them away with **Deny**.
- **Permissions for an organization** belong to those who manage the organization. As soon as a role of the organization mentions one, the
  roles alone decide.

## Write a module

[`tests/Audorix.Ruentis.SampleModule`](../tests/Audorix.Ruentis.SampleModule) is a complete example with a table, two permissions, three
addresses, a page and a worker. Its build output is a module folder you can install.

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
