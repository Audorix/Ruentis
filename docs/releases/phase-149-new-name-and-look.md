# Phase 149: The new name and look

Knock Twice is now called **Ruentis** wherever people see it, apart from the parts listed below that have a
phase of their own. This is the second visible step of the [renaming](../../ROADMAP.md#renaming-to-ruentis).
It reaches users with version 2.0, after Phase 154.

## What people see

- **The name** in the web app, setup wizard, website chat, emails, notifications, API reference, guides and
  examples, in English and Spanish.
- **The logo and icons** from [brand/](../../brand/README.md): the R beside the name, the speech bubble in the
  narrow navigation and as the icon of the browser tab and the installed web app.
- **New colours.** Teal on cool white in the light theme, mint on navy in the dark theme. The navigation is navy
  in both. Private chats stay violet, so they cannot be confused with others.
- **New fonts.** Inter for text and Manrope for headings. They come from your own server, never from a font
  service. Their licences are served with the app under `/licenses/`.

Pages, menus and settings are where they were.

## After an upgrade

Nothing has to be changed by hand.

| What | What happens |
| :-- | :-- |
| Sender name of emails | The setup wizard saved "Knock Twice" as the name. That exact name now counts as not chosen, so emails come from "Ruentis". Any other name stays. The sender **address** does not change. |
| Mail rules | People who sort mail by the name "Knock Twice" need to change their rule. |
| Installed web app | The browser changes the name and icon by itself, which can take some days. Installing it again does it at once. |
| Website chats | Existing ones keep their colour, name and code. New ones start with the new teal. |
| Sign-ins, addresses, API and settings | Unchanged. |
| Session list | The mobile app is shown as "Ruentis app", also in its present version. |

## What still has the old name

- The copyright notice and licence: Phase 150, after the legal review.
- The mobile app, its icon and identifier: Phase 151.
- Repository, Docker images and Docker Hub pages: Phase 152.
- Code, settings such as `CHATX_*`, headers and `ChatXWidget`: Phase 153. The new names will work next to the old
  ones. **Changed plan:** the old ones are removed in 3.0, not in 2.0, because 2.0 now comes directly after these
  phases and nobody would have had time to change over.
- The screenshots in the README, which show 1.2.1. They are replaced for 2.0.

## Also fixed

- The label "Language" on the profile page was almost invisible in the light theme.
- White numbers and check marks on the accent colours were hard to read in the dark theme.

## For developers

- Colours are the variables in `web/apps/chat-web/src/styles/theme.css`. `.cx-rail` repeats the dark set, so
  whatever is put in the navigation is drawn for navy.
- Text on the accent colour uses `--cx-on-primary`, which is navy in the dark theme. White on mint is not readable.
- Beside the logo the name is shown in lower case by CSS. In texts and in the code it is "Ruentis".
- `EmailOptions.CurrentFromName` holds the rule for the former sender name.
