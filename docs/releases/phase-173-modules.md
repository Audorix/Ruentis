# Phase 173: Extension points for optional modules

**Goal:** an optional module can add pages, permissions and background work to a server. Without modules nothing changes.

See [the guide](../modules.md) and ADR-074 in the [decisions](../ADR.md).

## What a module can add

- **Addresses** below `/api/v1/modules/<id>`, with the same sign-in, two-step rules and antiforgery token as the server's own.
- **Permissions** for the whole server or for an organization, given with the existing roles and groups.
- **Tables** in the server's database, created by the `migrate` command.
- **Pages** in the administration, in a new group "Modules".
- **Workers** in the background, and entries in the audit log.

The interfaces are a small library of their own, `Audorix.Ruentis.Modules`, without references to the rest of the server.

## When a module is faulty

Each step is tried separately: reading `module.json`, loading the code, adding services, adding addresses, checking the tables. An error switches
off this module only, and what it had added is taken back. **Admin → Overview** shows the state and the log the reason. A
worker that ends with an error starts again after a pause.

## What was needed in the server

- The list of permissions was fixed. Now each server has one of its own, with those of its modules. A role that still names a permission of a
  removed module can be changed as before.
- Two-step rules for administrators also cover permissions and addresses of modules.
- Somebody whose only right is a page of a module can open the administration and sees just that page.

## How it was checked

- `ModuleTests`, on SQLite and PostgreSQL: the example module with its permissions, table, page and audit entry; the `migrate` command while the
  server runs; removing the module; and a server with 17 faulty modules at once that keeps working.
- The example in the browser, on desktop and phone width and with the strict page policy, and the same server without modules.
