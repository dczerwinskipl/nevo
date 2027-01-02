# Build ApproveRefund from published NEvo guidance

Row 10, R48/AC50. Assign a fresh implementer who has not read Booking. Use the specified scenario as the brief and published repository guides alone for how to build it. No Booking code, framework internals as instructions or copied infrastructure. In examples/Concepts add RefundsModule, ApproveRefund, RefundOrder, RefundsDbContext and plain RenameShop as specified. Bind ApproveRefunds to ShopId, scope order reads, use the seen version, operation store and refunds.approve audit. Publish RefundApproved to the accounts handler for one entry.
 
In tests/NEvo.Examples.Concepts.Tests/RefundTests.cs exercise T45 (success, repeat, stale version, refusal and denial), both business refusals, wrong shop, lost rights, replay after later changes, rollback and one accounts entry. Show ordinary RenameShop needs none of this machinery. Run the independent example by its README. Record everything guessed, missing or requiring source inspection. Repair guide gaps and recheck from documentation. Surface any unresolved API gap for owner decision. Include the complete runnable path in the Concepts guide.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run nevo-specflow docs check and refresh indexes with --write if needed.
