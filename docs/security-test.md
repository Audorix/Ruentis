# Outside security test

For the people who test Ruentis, and for whoever hires them (Phase 163). An outside test has **not** taken place yet. This page is its
brief: what to test, on which installation, with which rules, and what we already know.

## Before the test

The owner of Ruentis:

- [ ] chooses testers who did not work on Ruentis ([questions to ask](#choosing-the-testers));
- [ ] agrees with them in writing on dates, the address to test, contacts, and permission to test it;
- [ ] tells the hosting provider if it asks for that;
- [ ] sets up a [test installation](#the-test-installation) from the version to be released, and a build of the mobile app for Android and,
      if there is one, iOS;
- [ ] hands over the accounts and marked messages on a safe way, not by plain email.

## What is tested

| Part | Where the code is |
| --- | --- |
| Server: API and live connections | `src/`, [API reference](api/README.md) |
| Web app | `web/apps/chat-web` |
| Website chat: `widget.js`, `/embed.html` and the visitor API | `web/apps/chat-web/public/widget.js`, `src/Api/…/Widgets` |
| Mobile app for Android and iOS | `mobile/`, [guide](mobile.md) |
| Docker images and nginx settings | `docker/`, [deployment](deployment-docker.md) |

The testers get the source code: it is public, and testing with it finds more in the same time.

**Not part of it:** Google, Microsoft, Apple, Expo, Zendesk, Cloudflare and AI providers themselves, other installations of Ruentis,
`ruentis.com` and `ruentis.app`, the hosting provider, phishing or other tricks on people, physical access, and flooding the server.
A single request that keeps the server busy for long **is** of interest; one is enough to show it.

## Rules

- Test only the agreed address, in the agreed time.
- Use only the accounts of the test installation and ones you create there.
- Stop and call when you see data that looks real, or reach a computer outside the test installation.
- Tell us about a critical finding on the same day, not in the report.
- Keep findings to yourself until we have fixed and published them together. Delete data and access within 30 days after the report.

## The test installation

On a Linux server of its own, with Docker, `curl` and a [proxy with HTTPS](deployment-docker.md):

```bash
export RUENTIS_API_IMAGE=audorix/ruentis-api:<version> RUENTIS_WEB_IMAGE=audorix/ruentis-web:<version>
bash scripts/security-test.sh start https://test.example.com
```

It uses the production setup with PostgreSQL and a server key, never real data, and no email leaves it. The proxy leads to
`http://127.0.0.1:8088`. In `~/ruentis-security-test` it writes:

- `accounts.txt`: ten accounts with new passwords, one for each role below;
- `marks.txt`: messages that start with `MARK-`, and who may see each. **Anyone else who sees one has found something.**

`stop` pauses it, `remove` deletes it with everything in it. It uses the network `172.30.0.0/24` like a real installation from the same
file, so it cannot run beside one.

| Account | Role |
| --- | --- |
| `operator` | Administrator of the installation. Must not be able to read any conversation |
| `auditor` | Looks at the administration, changes nothing |
| `alderowner`, `alderadmin`, `aldermember` | Organization Alder: owner, administrator, member |
| `alderagent` | Member of Alder who answers its website chat |
| `partner` | Guest of Alder, only in the partner room, sees nothing from before |
| `birchowner`, `birchmember` | Organization Birch, which has nothing to do with Alder |
| `outsider` | In no organization |

Add by hand what the agreed scope needs: company sign-in with a test identity provider, a webhook to a server of the testers, an AI
provider, Google or Microsoft sign-in.

## Questions to answer

**Sign-in.** Can someone take over an account: through password reset, confirmation links, Google, Microsoft, Apple or company sign-in,
passkeys, the codes of two-step sign-in, recovery codes or remembered devices? Can two-step sign-in be skipped, for example through the
app's sign-in or a password reset? Does a session end everywhere when it should?

**Who sees what.** Can Birch, `outsider` or `partner` reach anything of Alder, over the API, live connections, search, files, exports,
notifications or error messages? What does someone still get after leaving or being removed? Can a member become an administrator, or an
administrator of an organization one of the installation? Can `operator` read a conversation without leaving a trace?

**Bots.** Can a [bot](bots.md) read or write where it is not, or see messages from before it was added? Does its key open anything besides
`/api/v1/bot`? Does anything still go through after it was removed, paused or withdrawn? Can its label be avoided?

**Website chat.** Can a visitor see another visitor's case? Can a website that is not allowed use the chat? Can a visitor's message or
file harm the person who answers it? Are identity tokens checked properly?

**What comes from outside.** Messages with formatting, names, files and their previews, Slack and Teams exports, texts posted to a channel's secret address (`/api/v1/incoming/…`), incoming email, link addresses, and
answers of identity providers, webhooks and AI providers: can they run code, read files, or stop the server?

**Requests the server makes.** Webhooks, company sign-in, web push, AI providers and connected drives: can they reach the server's own
network or cloud metadata?

**Private chats and storage.** Does the server ever get the text of a private chat? What does a stolen database, disk or backup reveal
[with a server key](server-key.md)?

**Mobile app.** What is readable on a lost phone, in notifications, backups and logs? Can another app take over a sign-in or read shared
files? What happens on a network that someone else controls?

## What we know already

We checked these areas ourselves first and fixed what we found ([Phase 163](releases/phase-163-outside-security-test.md)). The following
are known and accepted for now. A way to make one of them worse is a finding.

- An email with a forged sender and a case number is added to that case, unless the mail provider rejects it (SPF, DKIM, DMARC).
- "Forgot password" can take a little longer for an address that has an account.
- A quoted reply can show a short part of a message from before someone joined the conversation.
- People can always see the others in conversations they take part in, also without the permission to find members.
- `organization.manage` includes API keys, which can read all website cases of the organization. `organization.members.manage` includes
  choosing who answers them. Whoever may edit roles and permissions can extend their own.
- Some limits can be passed by a few when many requests arrive at the same moment: pinned and scheduled messages, service accounts. Two
  owners who step down at the same moment could leave an organization without one.
- The mobile project uses a version of `css-select` with known slow patterns. It only reads images that are part of the app.
- Private chats protect the content, not who writes to whom and when.

## The report

For each finding: what is wrong, where, how to repeat it, what someone gains, how serious it is (CVSS 4.0 and a sentence in plain words)
and a suggestion. Also what was tested and found in order, what was not tested, the version, and the dates.

| Seriousness | What we do |
| --- | --- |
| Critical, high | Fixed and tested again **before the release in the app stores** and before a summary is published |
| Medium | Fixed before that too, or with a date and a reason |
| Low, note | Planned or accepted, with a reason |

Testing the fixes again is part of the order.

## The published summary

After the fixes: who tested what and when, which version, how many findings of each seriousness, how many are fixed and tested again, and
what is still open in general terms. The testers agree to the text. No details that help attack installations that are not updated yet, and
no "certified" or "secure": a test shows what was found in that time.

## Choosing the testers

- Which web, API and mobile products did you test in the last two years? May we see a report with the names removed?
- Who does the work, how many days, and how much of it by hand rather than with scanners?
- Do you test with the source code? Do you follow OWASP ASVS and MASVS?
- Have you tested products with several organizations, live connections and chat for other websites?
- How do you store our data and findings, and when do you delete them? Are you insured?
- Is testing the fixes again included? May we publish a summary with your name?
