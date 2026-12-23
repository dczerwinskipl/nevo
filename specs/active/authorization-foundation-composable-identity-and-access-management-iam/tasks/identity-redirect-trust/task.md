# NEvo.Iam.Identity: host-controlled trusted redirect URIs

Clients are registered with automatic consent, so a holder of `iam.clients.manage` can today send
users' codes to an address of their choice and act with those users' permissions (DEC-32,
architecture §7f "Trusted redirect destinations"; note 134d6d5e). The host now decides where codes
may go. It runs after `iam-mfa-enforcement`.

## Scope (`src/NEvo.Iam.Identity`)

- **Option:** `IamIdentityOptions.TrustedRedirectUris` (`Iam:Identity:TrustedRedirectUris`), complete
  redirect and post-logout URIs. It is read from host configuration only; no command or endpoint
  changes or bypasses it.
- **Matching:** ordinal comparison of the text as written, port and path included. No
  normalization, wildcard, prefix or approval of an origin.
- **Empty list:** outside Development nothing is trusted; the host starts and logs a Warning. In
  Development every well-formed URI is accepted, with a Warning. A list that is not empty applies in
  both.
- **Startup validation** of each entry, which names an invalid one: absolute, without fragment, user
  information or `*`. Outside Development `https`, except for the loopback literals `127.0.0.1` and
  `[::1]` with a fixed port, and private-use schemes in reverse-domain form. Only a **public** client
  may use these exceptions.
- **`RedirectTrust`** (internal) answers "is this URI trusted for this client type". It is used:
  1. in `IamClientWrites`, before the write, so `RegisterClient` (redirect and post-logout URIs) and
     `ChangeClientRedirectUris` cannot miss it. A refusal is the existing validation failure, with
     the audit reason `redirect-not-trusted`;
  2. at the authorize endpoint and on every authorization-code and refresh exchange: **all**
     redirect URIs registered for the client must be trusted;
  3. at the end-session endpoint, for the requested post-logout URI.
- **No redirect to a refused URI.** At the authorize and end-session endpoints the check is an
  OpenIddict **validation event handler** right after OpenIddict's own check of the registered URI,
  not code in the endpoint, so the server answers locally with 400. A refusal writes a Warning with
  the client id and no audit record. The design probed this for the authorize endpoint only
  (OpenIddict 7.10.1). For the end-session endpoint **H5 must prove it**; if the local error does not
  happen there, stop and record a decision request instead of redirecting.
- **Unchanged:** OpenIddict's own URI check, mandatory PKCE, the anti-escalation check over the
  client's `service:<clientId>` grants, and client credentials.
- **Existing hosts:** the test hosts and the example identity host get the list they need.
- Not built: a consent page, third-party applications, variable loopback ports.

## Tests (`tests/NEvo.Iam.Identity.Tests`)

The expected results in architecture §7f are binding.

| # | Test |
|---|---|
| H4 | Outside Development with an empty list: register, change, and authorize with a client written directly to the store, also with `prompt=none`, a wrong scope and without PKCE → all refused, nothing stored, every authorize response a local 400 without `Location`. A client-credentials client still works |
| H5 | An unlisted URI at registration, change and post-logout: another port, an explicit default port, path, letter case of the host, trailing slash, query, another path on a trusted origin → commands refused with `redirect-not-trusted`; **end-session: a local error and no redirect** |
| H6 | An existing client whose URI is removed from the list → authorize, code exchange and refresh refused, without a redirect |
| H7 | Invalid list entries outside Development → startup fails and names the entry. Loopback literals and a private-use scheme start, and only a public client may use them |
| H8 | An actor with every IAM permission → no command or endpoint changes the policy, and no client reaches an unlisted URI |
| H9 | A listed URI: the complete flow works; without PKCE, and with another listed URI not registered for that client, it is refused |

## Docs

- `docs/reference/packages/NEvo.Iam.Identity.md`: the configuration, exact matching, the exceptions
  for native applications, how to move a client to a new URI, that post-logout URIs change only by
  registering the client again, and that a client with automatic consent is a trusted first-party
  application. Update the text that calls `iam.clients.manage` administrator-level.
- `docs/usage/authorization.md` (IAM section): the list as a required production setting.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
