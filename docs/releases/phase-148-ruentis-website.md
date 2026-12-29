# Phase 148: The Ruentis website

The website for `ruentis.com` and `ruentis.app` is built. **It is not online yet**: that needs the owner's steps below. Nothing
changes for installations, and the product itself keeps its old name until Phase 149.

The website has its own repository, [Audorix.KnockTwice.Web](https://github.com/Audorix/Audorix.KnockTwice.Web). Its README
describes the settings, the DNS records and the checks after going online.

## Done

- **New design** from the Ruentis design proposal: logo, icons, colours, the fonts Inter and Manrope, a light and a dark theme.
  Claims in the proposal that are not true of the product, such as calls, were left out.
- **The name Ruentis** in all texts, in English and Spanish. A line on every page says that version 1.2.1 still has the old name.
- **Pages the app stores ask for**, in both languages:

  | Page | Address |
  | --- | --- |
  | Help and support | `https://ruentis.com/en/help` |
  | Privacy policy of the app | `https://ruentis.com/en/app-privacy` |
  | Deleting an account | `https://ruentis.com/en/delete-account` |

- **`ruentis.app`** shows a page about the mobile app and sends everything else to `ruentis.com`. Links that start with
  `https://ruentis.app/open` are reserved for opening the app. The files with which Android and iPhones check this are ready and
  wait for the app's permanent identifiers (Phases 127 and 151).
- **`push.ruentis.app`** is reserved for the push gateway (Phase 125).

## Open, for the owner

- [ ] Hosting for the website, with a certificate for `ruentis.com`, `ruentis.app` and `www.` of both.
- [ ] DNS records for these four names. `ruentis.com` and `ruentis.app` reach the server and show "Coming Soon" (29 December
      2026); the two `www.` names are missing. The steps are in `docs/windows-server.md` in the website's repository.
- [ ] A mailbox and an SMTP account for the contact form.
- [ ] Approval of both privacy texts, which are marked as drafts: how long inquiries are kept, and the company's name, address and
      email for privacy requests. The app stores do not accept a draft.
- [ ] Somebody who speaks Spanish natively reads the Spanish texts.
