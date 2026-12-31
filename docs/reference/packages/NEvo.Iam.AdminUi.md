---
id: packages.nevo-iam-admin-ui
type: reference
title: NEvo.Iam.AdminUi
status: draft
dependencies: []
summary: >
  The admin console of IAM embedded in a .NET library: MapNevoIamAdminUi serves the compiled files and config.json, and
  AdminUiOptions tells the console where IAM and its management API are.
read_when:
  - hosting the admin console (MapNevoIamAdminUi)
  - mapping the IAM management API under another path than /iam
---

# NEvo.Iam.AdminUi

## Purpose

`NEvo.Iam.AdminUi` embeds the compiled [admin console](../../../web/iam/README.md), so a host serves it without Node and without
files of its own. It references no IAM package: the console only talks to the public HTTP addresses of IAM.

It is not a package yet. It is not in `NEvo.sln`, and its build needs the compiled console: run `npm ci && npm run build` in
`web/iam` first ([what is missing](../../../web/iam/README.md#before-the-console-is-a-package)).

## Hosting

```csharp
app.MapNevoIam("/api/iam");                  // the management API: roles, permissions and the audit log
app.MapNevoIamIdentity("/api/iam");          // the rest of it: accounts and clients; both are at /iam without an argument
app.MapNevoIamAdminUi("/admin", options =>   // the console
{
    options.ApiBasePath = "/api/iam";
});
```

`path` is where the console is. `/` gives it the whole host, except for what the host maps itself.

| Option | Default | What |
| --- | --- | --- |
| `Authority` | `null` | the identity host; `null` when it is the host that serves the console |
| `ClientId` | `iam-admin` | a public client with the redirect URI `{console}/callback` |
| `ApiBasePath` | `/iam` | where the identity host has the management API. [`MapNevoIam`](NEvo.Iam.Web.md), [`MapNevoIamIdentity`](NEvo.Iam.Identity.md) and the host's own `me` must have this same prefix. It belongs to `Authority` |

`ApiBasePath` must begin with `/` and contain no `?`, `#` or `//`. Otherwise `MapNevoIamAdminUi` throws `ArgumentException`
when the host starts. A slash at the end is removed. The option does not map anything and does not change the addresses for
signing in (`/connect/…`, `/Account/…`).

The console also asks for the signed-in user at `{ApiBasePath}/me`. The management API has no such endpoint: the host maps it,
as the example's [`OwnProfile.cs`](../../../examples/BookingSystem/NEvo.Booking.Identity.Api/OwnProfile.cs) does.

## The configuration of the console

`MapNevoIamAdminUi` answers `{console}/config.json`:

```json
{ "authority": null, "clientId": "iam-admin", "apiBasePath": "/iam" }
```

Another web server can serve the same built files with a `config.json` of its own. Without `apiBasePath` the console uses `/iam`.
[`examples/IamConsole`](../../../examples/IamConsole/README.md#the-console-image-with-another-iam) does so with nginx.

A console on another origin than IAM needs CORS on the identity host.
