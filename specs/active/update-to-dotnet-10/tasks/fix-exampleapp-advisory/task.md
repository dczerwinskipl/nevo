# Clear the ExampleApp Microsoft.Bcl.Cryptography advisory

## Scope

Resolve GHSA-jhxf-6qff-p2jg introduced by the Aspire SQL integration migration. Existing restored assets show Microsoft.Bcl.Cryptography 10.0.15 in all four ExampleApp APIs, AppHost and ServiceDefaults. Recheck with current NuGet audit data and trace the dependency paths before changing pins.

Prefer the smallest compatible stable update to existing parent packages in Directory.Packages.props. Preserve the shared SDK policy, .NET 10 target, package boundaries and AppHost topology. Seek an owner decision if a new direct reference, change to dependency policy or other scope expansion is needed. Keep unrelated baseline advisories separate. Do not suppress audit warnings.

## Verification

1. Record the dependency paths, advisory source, versions before and after, and justification for each change. Force a fresh audited restore of NEvo.sln including transitive packages. Confirm across all six projects that no affected version resolves and the specific NU1903 clears. Unavailable audit data is inconclusive.
2. Run dotnet build and dotnet test synchronously at the root and confirm all suites pass. Verify the standalone event-sourcing test project still restores and builds separately. Check central version ownership and resolved graph changes per backend.
3. If the graph changes, repeat the live AppHost check in backend Verification. Record sanitized SQL Server, three database and Identity, ServiceB and ServiceA readiness and connectivity evidence. Include Documents.Api in build coverage. Distinguish environment failures from regressions.
