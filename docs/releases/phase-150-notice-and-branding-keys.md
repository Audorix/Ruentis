# Phase 150: The notice and the branding removal keys

**Status: built, legal review open.** Version 2.0 is not released before the wording is approved.

## The notice

The [license](../../LICENSE) requires a notice on every page. Only the name in it has changed:

> Copyright 2026 Ruentis by [audorix.com](https://audorix.com)

It is the same in the license, web app, website chat, setup wizard, mobile app and guides. A test compares them.
The conditions of the license are unchanged, and so is the address the notice links to.

No released version has shown the old wording: version 1.2.1 and earlier are under the plain MIT license, without
the notice. Someone who runs a copy of the source code from between 2026-12-01 and this change keeps the notice that
the license in that copy names, and gets the new one with the next update.

## Branding removal keys

Keys already issued keep working. Nobody needs a new one.

- A key names a customer and domains, not the product. The license lifts the condition for "that deployment", whatever
  the notice says.
- The start of a key, `KT1`, the setting `Branding:RemovalKey` and the signing key of Audorix stay as they are, also
  when the code is renamed in Phase 153.
- Tests hold a key issued before the renaming was finished and the fingerprint of the signing key. They fail if a
  later change would lock customers out.

## Not changed here

- The Docker Hub pages still describe the images of 1.2.1. They change in Phase 152.
- The copyright line at the top of the license, "Copyright (c) 2026 Audorix".
