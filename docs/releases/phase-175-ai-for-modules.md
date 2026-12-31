# Phase 175: AI for optional modules

**Goal:** conversations, answers of a fixed form, tools and search by meaning, under the same switches and limits as translation.

See [the guide](../modules.md#modules-that-use-ai) and ADR-076 in the [decisions](../ADR.md).

## What is new

- **AI assistants and search by meaning** in the settings of an organization. Each has its own switch, provider, monthly limit and usage.
  Owners see which modules use it, what for, and what is sent.
- **Two new services** under **Admin → Providers**, for installations that offer their provider to organizations.
- **`IModuleAi`** for modules. The version of the interfaces stays 1. The example module answers questions about its notes.

Without a module that uses AI, nothing changes and nothing new is shown to organizations. There are no new tables.

## Also corrected

The button in the emails about an AI limit opened a page that does not exist (since Phase 88). It now opens the organization's settings.

## Providers

| | Assistants | Search by meaning |
|---|---|---|
| Claude | Yes | No, Claude does not offer it |
| Compatible with OpenAI | Yes | Yes |
| Ollama (installation only) | Yes | Yes |

## Limits

- Text only: no images or files. Answers arrive whole.
- A conversation has up to 500,000 characters, 1,000 messages and 64 tools. An answer has 4 minutes.
- Search by meaning takes up to 64 texts at once, each up to 8,000 characters.
- Some newer OpenAI models want another name for the length limit (`max_tokens`) and refuse the request.
- The test of a provider asks for an answer of a fixed form. It does not try tools, which some small models do not know.

## How it was checked

- `AiConversationTests`: schemas, the order of messages, the installation's settings and the texts of the emails.
- `AiTests`, with simulated providers: an assistant with tools and search by meaning on SQLite and PostgreSQL, the switch, the limit and
  its email, rights, answers that were cut off, refused or of the wrong form, and conversations that change the provider.
- `ModuleTests`: a module with a wrong purpose is switched off, and the others keep working.
- The settings in the browser, on desktop and phone width, in English and Spanish, with a stand-in for the provider.

**Not checked:** real accounts with Claude or OpenAI, and a real Ollama server.
