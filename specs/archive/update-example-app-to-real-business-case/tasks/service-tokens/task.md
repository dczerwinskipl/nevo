# Keep the token between services, and answer 401 to a token without an issuer

A service asks the identity host for a token before every message. The host allows 60 requests a minute from one address, so above about 60 messages a minute reserving, changing and confirming fail with 500. And a token with `"iss": null` makes a service answer 500 instead of 401.

## Scope

**1. Keep a token** in `OAuthAuthenticationStrategy` (`NEvo.Web`), per instance

- Use it until shortly before it expires (`expires_in`): one minute before, but never earlier than after half of its time. An answer without a usable `expires_in` is not kept.
- **Callers that need a token at the same moment share one request and its result, also an error.** If they waited in a line instead, each would add its own 2 seconds while the identity host is down.
- A failed request is not kept. The next call asks again.
- No token and no secret in logs or errors.
- **No change of the public API.** If a time source is needed for the tests, keep it internal.
- `ServiceCalls.cs` creates a new strategy for every message, so it would never keep anything. Create it once for each service that is called, but **only when the first message is sent**: created with the options, the client factory waits for itself (known issue).

**2. A token without an issuer:** `IssuerOf` in `BearerAuthentication.cs` returns null instead of throwing.

**3. The failure table changes.** While a service has a token, a stopped identity host changes nothing for the calls between services. The architecture says so already. Adapt what shows the old behaviour:

- `ServicesFailureTests.WithoutTheIdentityHost_...` must start without a token, for example by restarting the service first. **Do not weaken its assertions.** Add the case with a token: the operations succeed.
- The walkthrough, "The identity host is down": the steps must again show what the text says. For example, stop the identity host **and** restart Reservations.

**Not in this Task:** a registration method for client credentials, scopes in the token request, and dropping a token when the receiver answers 401. The last one is a limit in the API draft.

## Tests

- The strategy: kept, renewed before the end, not kept without `expires_in`, one request for many callers at once, a shared error, a new try after an error.
- Booking services with the **default** `TokenRequestLimit` of 60 (the test host sets 1000): more than 60 messages in a minute all succeed.
- `AuthorizationScenarios.AMissingUnsignedOrForeignToken_Is401` with an unsigned token whose `iss` is null, in every mode.

## Docs

The reference of `NEvo.Web`, the limits in `guides.inbox-outbox`, the failure table and steps in `guides.example-app-walkthrough`, and the known issue about client credentials: it no longer says that every message gets a new token.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check --write`
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
- Run the changed walkthrough steps with the AppHost. If you cannot, say so.
