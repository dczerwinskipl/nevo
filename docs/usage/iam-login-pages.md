---
id: guides.iam-login-pages
type: product
title: IAM login pages
status: current
summary: >
  The sign-in, MFA, password reset and sign-out pages of NEvo.Iam.Identity: the default pages, the same pages with another
  name, logo and color, a custom template, and the contract between IAM and a template.
read_when:
  - showing the login pages of an identity host
  - putting another name, logo or color on the login pages
  - writing a template for the login pages, or changing the screen model
---

# IAM login pages

[`NEvo.Iam.Identity`](../reference/packages/NEvo.Iam.Identity.md) has the pages for signing in, MFA, a forgotten password and
signing out. The host maps them and chooses one of three levels in its configuration:

| Level | Settings of `Iam:Identity:Login` |
|---|---|
| The default pages | none |
| The default pages with the brand of the host | `Name`, `Logo`, `LogoDark`, `Color` |
| Pages of the host | `Template` |

```csharp
app.MapNevoIamIdentity(); // protocol endpoints, the management API and the sign-out page
app.MapNevoIamLogin();    // sign-in, MFA setup and password reset
```

A host with a login UI of its own in .NET leaves `MapNevoIamLogin` out and uses the services of
[Sign-in and self-service](../reference/packages/NEvo.Iam.Identity.md#sign-in-and-self-service).

## Settings

```json
{
  "Iam": {
    "Identity": {
      "Login": {
        "Name": "Contoso ID",
        "Logo": "branding/logo.svg",
        "LogoDark": "branding/logo-dark.svg",
        "Color": "#0f766e"
      }
    }
  }
}
```

| Setting | Default | Meaning |
|---|---|---|
| `Name` | `nevo Identity` | Shown in place of the logo and in the title of every page |
| `Logo` | none | An SVG, PNG or WebP file. The pages show it 32 px high and at most 240 px wide |
| `LogoDark` | `Logo` | The logo on a dark background |
| `Color` | the Nevo blue | One color, `#rgb` or `#rrggbb`. Buttons, links and focus rings are derived from it for the light and the dark theme; a color too light for white text is darkened |
| `Template` | none | The directory of a [custom template](#a-custom-template) |

Paths are relative to the content root of the host. The start fails and names the setting when a file is missing, a color is not
valid or a template does not fit this version.

The default pages are in English and Polish. They follow the browser until the user chooses a language, and the system for the
light or dark theme.

## A custom template

A template is a directory with static files. IAM keeps every decision: it checks the password, the codes and the antiforgery
token, and chooses the next screen. The template only draws a screen and posts its form.

```text
branding/login/
  index.html      the page of every screen
  template.json   the version of the contract and the screens this template draws
  login.js, login.css, images, fonts ...
```

`template.json`:

```json
{ "contract": 1, "screens": ["login", "two-factor", "logout"] }
```

IAM shows the default page for every screen that is not listed, with the `Name`, `Logo` and `Color` of the host. A template can
therefore start with one screen.

`index.html` has two marks, which IAM replaces:

```html
<!doctype html>
<html lang="en">
  <head>
    <base href="{{base}}" />
    <title>Contoso</title>
    <link rel="stylesheet" href="login.css" />
  </head>
  <body>
    <div id="root"></div>
    <script type="application/json" id="nevo-iam-screen">{{screen}}</script>
    <script type="module" src="login.js"></script>
  </body>
</html>
```

- `{{screen}}` is the [screen model](#the-screen-model) as JSON. It is required and belongs into a `script` element of the type
  `application/json`, where it is data and never code.
- `{{base}}` is the address of the template's files, `/_nevo/login-template/`. With `<base>` the files can use relative
  addresses. The addresses in the screen model start at the root of the host, so `<base>` does not change them.

The files of the directory are public. A changed file is served without a restart; a changed `template.json` needs one.

### The smallest script

```js
const screen = JSON.parse(document.getElementById('nevo-iam-screen').textContent);
const form = Object.assign(document.createElement('form'), { method: 'post', action: screen.action });
const input = (name, type, value = '') =>
  form.append(Object.assign(document.createElement('input'), { name, type, value }));

for (const [name, value] of Object.entries(screen.hidden)) input(name, 'hidden', value);
input('UserName', 'text');
input('Password', 'password');
form.append(Object.assign(document.createElement('button'), { textContent: 'Sign in' }));
if (screen.error) form.prepend('The sign-in failed.');
document.getElementById('root').append(form);
```

### Starting from the default pages

[`poc/iam-ui/web/login`](../../poc/iam-ui/web/login) has the sources of the default pages: React and Nevo UI, all screens, two
languages. `contract.ts` has the model as TypeScript types. Copy `web/login` with `web/shared`, change `outDir` in
`vite.login.config.ts`, add a `template.json` and point `Template` at the output.

## The screen model

| Field | Present | Meaning |
|---|---|---|
| `contract` | always | `1`. The number changes when a template has to change; new optional fields and new error codes do not change it |
| `kind` | always | The [screen](#screens) |
| `brand` | always | `name`, and when configured `logo` (`light` and `dark`, addresses) and `color` |
| `links` | always | Addresses: `login`, `forgotPassword` and `mfa`, which keep the [return address](#the-return-address); `home`, the root of the host; `continue`, where the user was going, or `home` |
| `hidden` | always | Fields to post back unchanged, among them the antiforgery token. Empty without a form |
| `action` | with a form | Where the form is posted |
| `application` | `login`, for a registered application | The name of the application that asked for the sign-in |
| `error` | after a refused form | A code, see below |
| `notice` | `forgot-password`, after the form | `reset-sent`: the message is on its way, if the account exists |
| `passwordRules` | `reset-password` | `length`, `uppercase`, `lowercase`, `digit`, `symbol` of the host's password policy |
| `sharedKey`, `authenticatorUri` | `mfa-confirm` | The key as text, and the `otpauth` address for a QR code |
| `recoveryCodes` | `recovery-codes` | Shown once; IAM keeps only what it needs to check them |

The answer is an ordinary form: `POST` to `action`, `application/x-www-form-urlencoded`, with every field of `hidden` and the
fields of the screen. IAM answers with a redirect or with the next page, so `fetch` does not fit.

### Screens

| `kind` | Fields | `error` | Then |
|---|---|---|---|
| `login` | `UserName`, `Password` | `sign-in-failed` | The application, `two-factor` or `mfa-start` |
| `two-factor` | `Code`: from the authenticator app, or a recovery code | `sign-in-failed` | The application |
| `forgot-password` | `UserName`: also an e-mail address | `request-failed` | The same screen with `notice` |
| `reset-password` | `Password` | `password-not-changed`; `reset-link-invalid`, also when the page opens: used or expired, ask for a new one at `links.forgotPassword` | `password-changed` |
| `password-changed` | no form | | A link to `links.home` or `links.login` |
| `mfa-start` | `AuthorizationCode`: optional, from an administrator | `enrollment-failed` | `mfa-confirm` |
| `mfa-confirm` | `Code` | `code-not-accepted` | `recovery-codes` |
| `recovery-codes` | no form | | A link to `links.continue` |
| `logout` | none, only the button | | The application, or the root of the host |

- Errors are codes, and the template has the texts. Show a general text for a code it does not know.
- `sign-in-failed` says neither whether the account exists nor whether it is locked. Do not guess in the text.
- `password-changed` comes without a session: a password set from a link signs out whoever was signed in in this browser, for example
  the administrator who opened the link of a new user.
- `mfa-start` appears by itself when an account must have MFA, and a signed-in user can open it at `/Account/Mfa`. An account
  with management permissions needs the code from an administrator, see
  [MFA](../reference/packages/NEvo.Iam.Identity.md#mfa).
- `logout` appears only when nobody proves that the user asked for it, see [Signing out](#signing-out).
- External identity providers are not supported yet, so the model has no list of sign-in methods.

## The return address

A sign-in starts at an address of the host, usually `/connect/authorize` of an application. The login page receives it as
`ReturnUrl`, and every step hands it on: the second factor, MFA setup, and the way to a forgotten password and back. After MFA setup
`links.continue` leads there, so the user ends in the application they came from. A template only has to use the addresses in `links`
and post the fields in `hidden`.

Only a path on the origin of the host is accepted; anything else counts as no address. The path may lie outside `PathBase`, so with
IAM at `/identity` an application at `/shop` can send its users here and get them back. The link in a password message carries no
address, because it may be opened in another browser: after it `password-changed` leads to `links.home`.

## Signing out

An application that sends `id_token_hint` signs its user out with one click: `/connect/logout` ends the session and returns to
the `post_logout_redirect_uri`. Without the hint, or with one of another user, the `logout` screen asks first, because a link on
any page could lead there.

## The addresses

`IamLoginPaths` has them as constants. A message for a new password leads to
`/Account/ResetPassword?userId=…&token=…`; the host builds that link in its `IEmailSender<IamUser>`.

| Path | |
|---|---|
| `/Account/Login`, `/Account/TwoFactor` | Sign-in |
| `/Account/ForgotPassword`, `/Account/ResetPassword` | A new password |
| `/Account/Mfa`, `/Account/Mfa/Confirm` | MFA setup |
| `/_nevo/login`, `/_nevo/login-template`, `/_nevo/login-logo` | Files of the pages |

## Changing the default pages

The package embeds the compiled pages from `src/NEvo.Iam.Identity/Login/Template`, so a host needs no Node and no files. After a
change in `poc/iam-ui/web/login` or `web/shared`:

```bash
cd poc/iam-ui/web
npm ci
npm run build:login   # writes src/NEvo.Iam.Identity/Login/Template; commit it with the sources
```

For work with live reload run `npm run dev`, and start a host with `Iam__Identity__Login__Template` set to the full path of
`poc/iam-ui/web/login/dev`.
