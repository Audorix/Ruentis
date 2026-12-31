# Standby chat for an outage

When a company's usual chat service or its internet connection is down, people can keep talking on Ruentis, on the company's own server.
This guide prepares the server, the office network and the people. Do it while everything works, and [practise it](#practice-run).

Ruentis does not replace a backup, and it helps only while the server and the office network have power. Keep it apart from the systems it
stands in for: not on the same computer, and not behind the same sign-in service only.

## What works without internet

| Works in the office network | Stops until the internet is back |
| --- | --- |
| Signing in with a password, also with a code from an authenticator app | Signing in with Google, Microsoft or your company's online sign-in |
| Messages, groups, channels, search | Notifications to phones and closed browsers |
| Files on the server's disk or on an S3-compatible server in the office | Files in cloud storage and on a company drive |
| The mobile app while it is open, on the office Wi-Fi | The mobile app outside the office, unless it reaches the server another way |
| Website chat for visitors who can reach the server | Website chat for visitors on the internet |
| Email through a mail server in the office | Email through an outside service, and so new passwords |
| | New accounts and "Forgot your password?", if Turnstile is on |
| | AI: translation, summaries, transcripts |

People who are signed in stay signed in. The server can be restarted during an outage.

When only the usual chat service is down and the internet works, nothing in the right column stops.

## 1. The server

Install Ruentis in the office as in [Deploying with Docker](deployment-docker.md). In addition:

- Put the server, the switches, the Wi-Fi and the router that answers names on an uninterruptible power supply.
- Give the server a fixed address in the office network, for example `192.168.10.20`.
- Download updates while the internet works. The images are then on the server, and it starts without downloading anything.
- If you use a mail server in the office, people can also set new passwords during an outage, unless Turnstile is on.

## 2. A name that works in the office

Everyone uses the same address in normal times and during an outage, for example `https://chat.example.com`.

1. Use a name of a domain that belongs to your company.
2. Add the name to the DNS server **in the office** (often the router or the Windows domain controller), with the server's address in the
   office. Without internet, only this DNS server can answer.
3. Make sure computers and phones on the office network use this DNS server. **Browsers can have their own** ("Secure DNS"): turn it off on
   company computers, or the name is not found during an outage.

If the server should also be reachable from outside, the public DNS holds its public address, and the office DNS the one in the office.

## 3. A certificate that works without internet

Browsers and the app need HTTPS. A certificate is checked on the device itself, so it works without internet **until it expires**.

**Recommended: a normal certificate for your own name.** All devices trust it, phones too. The server does not have to be reachable from
the internet for this: the certificate authority checks a DNS entry instead of the website ("DNS-01"). Caddy does it with the
[module for your DNS provider](https://caddyserver.com/docs/automatic-https#dns-challenge), certbot with a DNS plugin.

- Renewal needs internet. It usually happens when a third of the time is left, so a certificate from Let's Encrypt lasts for an outage of
  some weeks, not months.
- Watch the expiry date, and renew before planned work on the network.

**Alternative: a certificate authority of your own.** It never needs the internet, but every device has to trust it. In Caddy:

```text
chat.example.com {
    tls internal
    reverse_proxy 127.0.0.1:8080
}
```

Caddy keeps the authority's certificate in its data folder, in `pki/authorities/local/root.crt`. Install it on the computers, for
example with a Windows group policy. **The Ruentis app for Android does not accept it**, because Android apps trust only the authorities that
come with Android. Use this way only if people use a browser on computers.

## 4. Where to keep files

| | The server's own disk | S3-compatible server in the office |
| --- | --- | --- |
| Suits | One Ruentis server | Several Ruentis servers, or very many files |
| To run | Nothing extra | One more server, with updates and monitoring of its own |
| Backup | Together with the database ([script](encrypted-backups.md)) | Its own, at the same point in time as the database |
| Encryption | With the [server key](encrypted-files.md) | By that server: [check that it does](encrypted-files.md#s3-and-similar-services) |

**Choose the disk unless you have a reason not to.** For S3, set the address in the office under **Admin → Providers → Storage**, by a name
that the office DNS knows. Files in cloud storage and on a company drive do not open during an outage; copy those you need for an
emergency, such as phone lists, into a channel.

## 5. Accounts and passwords

During an outage nobody can set a new password by email. Prepare this:

1. Open **Admin → Users** and choose **No password or passkey**. These people sign in only with another service. When it is out of reach,
   they cannot sign in.
2. Ask each of them to choose **Forgot your password?** on the sign-in page and set a password. They can still use the other service
   afterwards.
3. Let everybody sign in once and stay signed in, on the computer and in the app.
4. Have at least two administrators with a password.

A sign-in service that runs in your office works during an outage too. It needs
[`Integrations:AllowPrivateNetworks`](development/configuration.md). A passkey works if it is on the same device, in its password
manager or on a hardware key. Using the passkey of a phone on a computer needs internet.

## 6. Tell people

Write down on paper or on a card: the address, that phones need the office Wi-Fi and the app **open** to get messages, which channel is
for emergencies, and who helps.

## Practice run

Do this once after the setup, and then every six months. It takes about half an hour. Announce it, because the internet is off for
everybody in that network.

**Before**

- [ ] The last backup is good (**Admin → Overview**).
- [ ] The list **No password or passkey** is empty, or you know who is in it.
- [ ] The certificate is valid for at least 30 more days.
- [ ] A phone and a computer that have not been used for Ruentis before are ready.

**Turn the internet off** at the router: unplug the line, not the office network. On a phone, turn mobile data off as well.

- [ ] A website such as `example.com` no longer opens.
- [ ] A person who was signed in opens Ruentis and writes a message.
- [ ] A person signs in with email and password on the computer that was not used before.
- [ ] A phone on the office Wi-Fi opens the app and gets the message while it is open.
- [ ] Somebody sends a file and somebody else opens it. A file from last week opens too.
- [ ] Search finds an older message.
- [ ] Restart the Ruentis server. After a few minutes people can write again.

**Turn the internet on again**

- [ ] Phones get notifications again.
- [ ] Write down what did not work, who fixes it and by when.

## Try it without your own network

`scripts/outage-test.sh` builds a complete installation on throwaway data, in a network without any way out, and checks signing in,
messages, files, search and website chat. It needs Docker and bash, and deletes everything afterwards.

```sh
bash scripts/outage-test.sh
```

It tests Ruentis, not your network, so it does not replace the practice run.
