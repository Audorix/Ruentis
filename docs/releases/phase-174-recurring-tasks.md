# Phase 174: Recurring tasks

**Goal:** work that repeats at chosen times, in a chosen time zone, with pause and history.

See [the guide](../recurring-messages.md) and ADR-075 in the [decisions](../ADR.md).

## What is new

- **Messages that repeat:** every day, on chosen weekdays or every month. They are created from **Send later** and managed under
  **Activity → Scheduled**.
- **A right for organizations:** `messages.recurring`. Every member has it until a role decides; guests never have it.
- **Tasks of modules:** a module can repeat its own work with `IModuleSchedule`. The version of the interfaces stays 1.

## How it works

- The tasks are in the new table `recurring_tasks`, and what happened in `recurring_runs`. Run `migrate` when you upgrade, as always.
- A server claims a due task, so each runs on one server only. At most four run at once, and only one for each organization or person.
- If a server stops in the middle, another one repeats the run. A message is not sent twice.

## Limits

- 20 repeating messages for each person, and 100 tasks for each organization and module.
- A run has 5 minutes.
- No files, answers or threads, and not in website chats.
- The mobile app does not show repeating messages yet.

## How it was checked

- `RecurrenceRuleTests`: both changes of the clocks, a change at midnight, short months, and long breaks.
- `RecurringTests`, on SQLite and PostgreSQL: sending, changing, pausing and history; a right taken away; leaving a channel; a disabled
  or deleted account; several servers at the same moment; a server that stops after sending; and three days without a server.
- `ModuleTests`: the task of the example module.
- The dialog and the list in the browser, on desktop and phone width.
