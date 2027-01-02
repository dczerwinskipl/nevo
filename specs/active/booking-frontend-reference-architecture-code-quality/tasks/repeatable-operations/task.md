# Remember final command outcomes in the NEvo pipeline

Row 4, F5, A1–6/24, AC39/41/48. Implement exactly the opt-in contracts and both stages at 350 across NEvo.Messaging, Authorization integration, Audit, EntityFramework integration and Web. Use Principal.ToKey(), approved fingerprint and one transactional claim. Commit result with change. After rollback store only definitive refusals separately with the documented timeout and competing-outcome rules. No persistent pending state. Add bounded cleanup per Data and persistence.
 
Test every F5 rule and N1/2/10 outcome, including missing registration, binding or shared transaction, nested messages, malformed/future IDs, permission before lookup, expired/reused audit, replay silence, cross-user keys, parallel claims, refusal race, failed recording, rollback and lost commit response. Use a clock for retention, concurrent cleaners and batch boundaries. Verify unaffected opt-out, inbox and outbox. Run dotnet test tests/NEvo.Messaging.EntityFramework.Tests --filter Category=SqlServer.
 
Publish the repeatable operations usage guide with complete registration, permissions, transaction sequence and recovery, package pages, stage compatibility, audit, authorization, choosing-packages, pipeline, processing-model, failure-semantics, extension-points and inbox comparison. Supply enough guidance for a documentation-only consumer to implement AC50.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Keep existing package directions and opt-in behaviour. Add no package or reference. For each F change include package tests, compatibility notes and a before/after consumer comparison for AC39.

Run nevo-specflow docs check and refresh indexes with --write if needed.

Test missing store and wrong transaction explicitly. Verify only repeatable messages receive 503 operation.try-again for exhausted races or database timeouts. Document that results must remain safe to disclose throughout retention.
