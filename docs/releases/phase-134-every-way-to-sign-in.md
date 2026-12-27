# Phase 134: Every way to sign in

People can sign in to the mobile app with Google, Microsoft, Apple or their organization, create an account, reset a
forgotten password and delete their account. **Sign in with Apple** is new on the web too. See
[ADR-059](../ADR.md#adr-059-signing-in-to-the-app-through-the-phones-browser) for how the browser and the app work
together.

> **Not tried on a real phone, or with real Google, Microsoft or Apple accounts, yet.** The checks to make are at the
> end of this page.

## In the app

- **Continue with Google, Microsoft or Apple** opens the phone's browser and comes back signed in. The app shows what
  the server offers.
- **Sign in with your organization** uses the email address in the field above. Its domain leads to the organization's
  own sign-in.
- **Forgot your password?** and **Create an account** open the server's page in a browser window, with a link back to
  the app. New accounts are offered only where the server allows them.
- **Settings**, **Delete my account…** deletes the account, with the same rules and texts as on the web.

## On iPhones

Apple asks apps with Google or Microsoft sign-in to offer an equally private one beside it. On iPhones and iPads, the app
therefore shows Google and Microsoft only when the server offers Apple too. Without it, the page says that a password can
be set with **Forgot your password?**.

## Also fixed

- **Organization single sign-on never finished.** The sign-in did not record which provider it used, so everybody came
  back with an error, on the web too. It is now tested from start to end.
- **Cancelling at Google or Microsoft** ended on an error page of the server. It now leads back to sign-in with an
  explanation.

## Upgrading

The database does not change. The app needs a **new build**: it contains two new Expo packages, `expo-web-browser` and
`expo-crypto`. Since [Phase 135](phase-135-app-and-server-versions.md), it also needs a server with that phase.

Google, Microsoft and organizations need no new settings: the redirect addresses are the same as for the web.

To offer Sign in with Apple, you need an Apple developer account:

1. Create a **Services ID** with **Sign in with Apple**. Enter the server's domain and the return URL
   `https://<your server>/api/v1/auth/external/signin-apple`.
2. Create a **key** for Sign in with Apple and download the `.p8` file.
3. Set `Authentication:Apple:ClientId` (the Services ID), `TeamId`, `KeyId` and `PrivateKey` (the contents of the file).
   See [Configuration](../development/configuration.md#authentication-external-sign-in).
4. People can hide their address from you. Register the address your server sends from at Apple, under **Sign in with
   Apple for Email Communication**, or its emails do not reach them.

## Known limits

- An existing account is not connected to Google, Microsoft or Apple by itself, as before: its owner signs in with the
  password.
- The web sign-in page has no **Sign in with your organization** yet. People there use the link from the organization's
  settings.
- After a forgotten password, the link in the email opens the browser. The new password is then used in the app.
- Anyone can ask the server which organization signs in a given email domain, and gets its name.

## To check on real phones

1. With each provider the server has: sign in, sign out, sign in with another account. Cancel once: the app says so.
2. Start a sign-in, switch to another app in between, go back to the browser and finish: the app is signed in.
3. Sign in with an organization's address, and with an address no organization has.
4. Create an account, confirm it from the email, and sign in to the app.
5. Reset a password and sign in with the new one.
6. Delete a test account made with Apple. It disappears from the phone's settings, under **Sign in with Apple**.
7. On an iPhone, with a server without Apple: Google and Microsoft are not shown.
