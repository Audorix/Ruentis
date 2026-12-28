# Ruentis name and brand

Knock Twice becomes **Ruentis** ([plan](../ROADMAP.md#renaming-to-ruentis)). The web app uses these files since Phase 149, the
mobile app since Phase 151. Change something here first, then in the web app, the mobile app and the website.

## Spelling

- In text: **Ruentis**, with a capital R, in English and Spanish. Not RUENTIS, and not translated.
- All lower case only in the logo, and in technical names: `ruentis`.
- "Ruentis by Audorix" where the publisher is named.

## Addresses

- `ruentis.com`: website, documentation, support and privacy policy.
- `ruentis.app`: links that open the app (`/open`). The push gateway gets `push.ruentis.app`. Companies with their own server keep their own address.

## Logo

- The icon is a navy speech bubble with a mint R: `icons/ruentis-icon.svg`. On dark backgrounds use
  `icons/ruentis-icon-on-dark.svg`, whose bubble is lighter.
- Beside text, use a lockup from `logo/`: `light` on light backgrounds, `inverse` on dark ones, `mono` for one colour.
- Leave a quarter of the icon's width free around it. Do not stretch, rotate or recolour it.

| File in `icons/` | For |
| --- | --- |
| `favicon.ico`, `ruentis-icon.svg`, `ruentis-icon-192.png`, `-512.png` | Browser and installed web app |
| `web-maskable-512.png`, `apple-touch-icon-180.png` | Installed web app where the phone cuts the shape |
| `ios-1024.png` | App Store and iPhone, without transparency |
| `android-foreground-1024.png` | Android icon, in front of white `#FFFFFF` |
| `android-monochrome-1024.png` | Android icon where the person chose icons in one colour |
| `notification-96.png` | Android notifications, white only |

## Colours and fonts

`tokens.css` has the colours for light and dark. Mint is not for text on light backgrounds; use teal there. Compared with the
design proposal, the grey, success, warning and danger colours for text are a little stronger, so that they can be read.

Headings and the logo use Manrope, everything else Inter. Both have the SIL Open Font License. The lettering in the logo is drawn,
so it needs no font. The web app has the fonts in `web/apps/chat-web/src/assets/fonts` and their licence texts in
`web/apps/chat-web/public/licenses`. In the navigation the name is text in Manrope, which looks the same.
