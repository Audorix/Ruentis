# Phase 125: Push gateway

**Goal:** the servers of all companies can notify phones with the one published app, without getting Audorix's Google and Apple credentials.

See [the guide](../push-gateway.md) and ADR-079 in the [decisions](../ADR.md).

## What is new

- **A separate small program**, the push gateway, which Audorix runs. It is part of the public code, so anyone can check what it does.
- **It never gets a text or a name.** A server hands over the phone's token and a random id. The phone asks its own server for the rest.
- **Servers register themselves** and get a key of their own, which they can replace or give back.
- **Phones that are gone are reported back**, so that servers forget them.
- **Limits** for each server, phone and address stop misuse. Audorix can block a server at the command line.
- **Phones are counted, not limited.** A setting for the limit of free phones is ready and switched off until the number is decided.

## Upgrading

Nothing changes for installations: servers and the app do not use the gateway yet. That is Phase 126.

Servers with their own credentials send as before. Their log no longer contains the address of each request to Google and Apple, which included
the token of iPhones.

## How it was checked

- `PushGatewayTests` start the real program and invent Google and Apple: what they get to read, one result for each phone, wrong and replaced
  keys, blocking, every limit, forgetting old rows, and that neither the database nor the log contains a key or a token.
- `NativePushTests` still pass: sending with a server's own credentials now uses the same code as the gateway.
- The container starts as a restricted user with a read-only file system, registers a server and keeps it after a restart.

**Not checked:** real Google and Apple credentials and phones, and the address `push.ruentis.app`. The gateway is not running anywhere yet.
