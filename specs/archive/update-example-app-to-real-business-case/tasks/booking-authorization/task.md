# Complete roles, IAM and the three modes

Replaces the provisional `local-roles` of the monolith and carries the authorization scenarios of ServiceA over (R9, R16, D11, D13, AC7, AC14, AC15).

## Scope

- **Monolith: embedded IAM.** Its own database, management at `/iam`, sign-in at the identity host, also from Swagger, and an administrator from the bootstrap configuration.
- **Services: `claims-roles` and `local-roles`**, one launch profile per mode. In both modes a service also accepts the tokens of the identity host, because the other services call it with them. The permission for
  `/dispatch` is a configured grant for the principal of the calling service.
- **Role templates**, composed in the hosts from the permissions of the modules and used in all modes: reception, maintenance planner, hotel manager, and an administrator **without** business permissions.
- **The administrator (R16) and the rule "nobody can give what they do not hold".** The *role* has no business permissions. The *first* administrator also gets the business permissions to hand on, as separate
  bootstrap grants, as ServiceA does today ([authorization guide](../../../../../docs/usage/authorization.md)). So this one person has business access, from these grants and not from the role. The walkthrough has to
  say so.

## Tests

Take every item of "What the replacement must preserve" and give it a test in `tests/NEvo.Booking.Tests`, started from the **real launch profiles**. The invoice scenario becomes:

| Invoice example | Booking system |
|---|---|
| Company | Hotel |
| Moving an invoice out of the permitted company | An operation whose target is a hotel outside the scope |
| Approval limit in a permission condition | A condition in a permission of one module. Choose a small one that fits the domain and is no new business rule |
| ServiceB called with client credentials | `/dispatch` of Availability |

Embedded IAM:

- a second administrator with only the role sees no business data and cannot assign the role reception;
- refused over-delegation with its audit entry; MFA for management outside Development;
- IAM and business data in separate databases;
- "an inbox that leaves IAM commands alone": the monolith has no inbox (D7), so test this where an inbox exists, or name the existing test of the framework.

**Result for the next Tasks:** a table in the feedback with each old test of `NEvo.ExampleApp.Tests` and its replacement. `remove-example-app` deletes the old tests only with this table.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
