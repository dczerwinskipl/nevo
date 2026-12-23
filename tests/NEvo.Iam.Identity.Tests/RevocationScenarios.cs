using System.Diagnostics;
using System.Net;
using LanguageExt;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Iam.Guards;
using NEvo.Iam.Identity.Clients;
using NEvo.Iam.Identity.Protocol;
using NEvo.Transactions;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity.Tests;

/// <summary>
/// Protocol revocation and pruning (decision 90bf2fef) as scenarios that run on every verified relational provider: SQLite
/// (<see cref="SqliteRevocationTests"/>) and SQL Server (<see cref="SqlServerRevocationTests"/>).
/// </summary>
internal static class RevocationScenarios
{
    private static IOpenIddictTokenManager Tokens(IServiceProvider services) => services.GetRequiredService<IOpenIddictTokenManager>();

    private static IOpenIddictAuthorizationManager Authorizations(IServiceProvider services)
        => services.GetRequiredService<IOpenIddictAuthorizationManager>();

    private static async Task<(IdentityHost Host, IamUser User, string Authorization, string Application)> IssuedAsync(string? sqlServer)
    {
        var host = await IdentityHost.StartAsync(sqlServer);
        var alice = await host.CreateUserAsync("alice");
        await host.AuthorizationCodeAsync("alice");
        var authorization = host.Authorizations().Single().Id!;
        var application = host.Read(db => db.Set<OpenIddictEntityFrameworkCoreApplication>().Single(a => a.ClientId == IdentityHost.WebClient).Id!);
        host.Spy.Clear();
        return (host, alice, authorization, application);
    }

    public static async Task EveryRevocationSucceedsInsideAnOperation(string? sqlServer)
    {
        (string Name, Func<IServiceProvider, string, string, string, Task> Revoke)[] methods =
        [
            ("tokens by subject", async (s, subject, _, _) => await Tokens(s).RevokeBySubjectAsync(subject)),
            ("tokens by authorization", async (s, _, authorization, _) => await Tokens(s).RevokeByAuthorizationIdAsync(authorization)),
            ("tokens by application", async (s, _, _, application) => await Tokens(s).RevokeByApplicationIdAsync(application)),
            ("tokens by filter", async (s, subject, _, application) => await Tokens(s).RevokeAsync(subject, application, null, null)),
            ("authorizations by subject", async (s, subject, _, _) => await Authorizations(s).RevokeBySubjectAsync(subject)),
            ("authorizations by application", async (s, _, _, application) => await Authorizations(s).RevokeByApplicationIdAsync(application)),
            ("authorizations by filter", async (s, subject, _, application) => await Authorizations(s).RevokeAsync(subject, application, null, null))
        ];

        var (host, alice, authorization, application) = await IssuedAsync(sqlServer);
        await using var owned = host;

        // One host: each method after the first gets a new authorization with new tokens.
        foreach (var (name, revoke) in methods)
        {
            if (name != methods[0].Name)
            {
                var known = host.Authorizations().Select(a => a.Id).ToHashSet();
                await host.AuthorizationCodeAsync("alice");
                authorization = host.Authorizations().Single(a => !known.Contains(a.Id)).Id!;
                host.Spy.Clear();
            }

            IdentityHost.Ok(await host.Operation(s => revoke(s, alice.Id, authorization, application)));

            if (name.StartsWith("tokens", StringComparison.Ordinal))
                host.Tokens().Should().OnlyContain(t => t.Status == Statuses.Revoked, name);
            else
                host.Authorizations().Should().OnlyContain(a => a.Status == Statuses.Revoked, name);
            host.Spy.Bulk().Should().BeEmpty(name);
            host.Spy.Commits.Should().Be(1, name);
        }
    }

    /// <summary>T17, OpenIddict revocation case: tracked revocation counts toward completeness.</summary>
    public static async Task ARevocationWithoutItsRecordIsRolledBack(string? sqlServer)
    {
        var (host, alice, _, _) = await IssuedAsync(sqlServer);
        await using var owned = host;
        var tokens = host.Tokens().Select(t => (t.Id, t.Status)).ToList();
        var authorizations = host.Authorizations().Select(a => (a.Id, a.Status)).ToList();

        Func<IServiceProvider, Task>[] revocations =
        [
            async s => await Tokens(s).RevokeBySubjectAsync(alice.Id),
            async s => await Authorizations(s).RevokeBySubjectAsync(alice.Id)
        ];

        foreach (var revoke in revocations)
        {
            host.Spy.Clear();
            var result = await host.Operation(revoke, record: false);

            IdentityHost.Error(result).Should().BeOfType<AuditRecordMissingException>();
            host.Tokens().Select(t => (t.Id, t.Status)).Should().BeEquivalentTo(tokens);
            host.Authorizations().Select(a => (a.Id, a.Status)).Should().BeEquivalentTo(authorizations);
            // The failure record commits in its own transaction; the revocation's transaction never does.
            host.Spy.Commits.Should().Be(1);
        }

        IdentityHost.Ok(await host.Operation(revocations[0]));
        host.Tokens().Should().OnlyContain(t => t.Status == Statuses.Revoked);
    }

    public static async Task DeletingAnAuthorizationAndAnApplicationJoinsTheOperation(string? sqlServer)
    {
        var (host, _, authorization, application) = await IssuedAsync(sqlServer);
        await using var owned = host;

        IdentityHost.Ok(await host.Operation(async s =>
            await Authorizations(s).DeleteAsync((await Authorizations(s).FindByIdAsync(authorization))!)));
        host.Authorizations().Should().BeEmpty();
        host.Spy.Commits.Should().Be(1);

        host.Spy.Clear();
        IdentityHost.Ok(await host.Operation(async s =>
        {
            var applications = s.GetRequiredService<IOpenIddictApplicationManager>();
            await applications.DeleteAsync((await applications.FindByIdAsync(application))!);
        }));

        host.Read(db => db.Set<OpenIddictEntityFrameworkCoreApplication>().Count(a => a.ClientId == IdentityHost.WebClient)).Should().Be(0);
        host.Spy.Commits.Should().Be(1);
        host.Spy.Bulk().Should().BeEmpty();
    }

    public static async Task PruningRemovesExpiredRows(string? sqlServer)
    {
        await using var host = await IdentityHost.StartAsync(sqlServer);
        var pruning = host.Services.GetRequiredService<IamTokenPruningService>();

        // Twice: the second run executes the queries from EF's warm cache.
        for (var run = 0; run < 2; run++)
        {
            await SeedExpiredAsync(host, 3);
            host.Spy.Clear();

            var removed = await pruning.PruneAsync(default);

            removed.Tokens.Should().Be(3);
            removed.Authorizations.Should().Be(1);
            host.Tokens().Should().BeEmpty();
            host.Authorizations().Should().BeEmpty();
            host.Spy.Bulk().Should().BeEmpty();
        }

        await SeedExpiredAsync(host, 2);
        IdentityHost.Ok(await host.Operation(async s =>
        {
            await Tokens(s).PruneAsync(DateTimeOffset.UtcNow.AddDays(-14));
            await Authorizations(s).PruneAsync(DateTimeOffset.UtcNow.AddDays(-14));
        }));
        host.Tokens().Should().BeEmpty();
        host.Authorizations().Should().BeEmpty();
    }

    /// <summary>OpenIddict's concurrency contract: a stale entry is not overwritten.</summary>
    public static async Task AConcurrentChangeIsNotOverwritten(string? sqlServer)
    {
        var (host, alice, _, _) = await IssuedAsync(sqlServer);
        await using var owned = host;
        var id = host.Tokens().First(t => t.Status == Statuses.Valid).Id!;

        // One token: TryRevokeAsync on a stale instance reports false.
        await using (var stale = host.Scope())
        {
            var token = (await Tokens(stale.ServiceProvider).FindByIdAsync(id))!;
            await TouchAsync(host, id);
            using (IamProtocolScope.Begin())
                (await Tokens(stale.ServiceProvider).TryRevokeAsync(token)).Should().BeFalse();
        }

        host.Tokens().Single(t => t.Id == id).Status.Should().Be(Statuses.Valid);

        // A set of tokens inside an operation: the conflict fails the operation and nothing is committed.
        await using (var scope = host.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            _ = await db.Set<OpenIddictEntityFrameworkCoreToken>().ToListAsync();
            await TouchAsync(host, id);

            var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<Unit>(
                "test.revoke", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async _ =>
                {
                    await Tokens(scope.ServiceProvider).RevokeBySubjectAsync(alice.Id);
                    scope.ServiceProvider.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.revoke"));
                    return Unit.Default;
                });

            result.IsLeft.Should().BeTrue();
        }

        host.Tokens().Should().NotContain(t => t.Status == Statuses.Revoked);

        // Outside an operation (protocol scope) the other rows are still revoked and the call fails, as in OpenIddict.
        await host.AuthorizationCodeAsync("alice");
        await using (var scope = host.Scope())
        using (IamProtocolScope.Begin())
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            _ = await db.Set<OpenIddictEntityFrameworkCoreToken>().ToListAsync();
            await TouchAsync(host, id);

            var revoke = async () => await Tokens(scope.ServiceProvider).RevokeBySubjectAsync(alice.Id);

            await revoke.Should().ThrowAsync<AggregateException>();
        }

        host.Tokens().Single(t => t.Id == id).Status.Should().Be(Statuses.Valid);
        host.Tokens().Where(t => t.Id != id).Should().OnlyContain(t => t.Status == Statuses.Revoked);
    }

    /// <summary>Set-based DML stays rejected before SQL: untagged, and tagged without a permit.</summary>
    public static async Task UnauthorizedBulkCommandsAreRejected(string? sqlServer)
    {
        var (host, _, _, _) = await IssuedAsync(sqlServer);
        await using var owned = host;
        var before = host.Tokens().Select(t => (t.Id, t.Status)).ToList();

        await using var scope = host.Scope();
        var tokens = scope.ServiceProvider.GetRequiredService<IamDbContext>().Set<OpenIddictEntityFrameworkCoreToken>();
        var tag = IamProtocolOperation.TagFor("token-revoke", "OpenIddictTokens");
        using (IamProtocolScope.Begin())
        {
            for (var execution = 0; execution < 2; execution++)
            {
                var untagged = () => tokens.ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, Statuses.Revoked));
                var tagged = () => tokens.TagWith(tag).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, Statuses.Revoked));
                var delete = () => tokens.ExecuteDeleteAsync();

                await untagged.Should().ThrowAsync<AuditOperationRequiredException>();
                await tagged.Should().ThrowAsync<AuditOperationRequiredException>();
                await delete.Should().ThrowAsync<AuditOperationRequiredException>();
            }
        }

        host.Spy.Writes("OpenIddictTokens").Should().BeEmpty();
        host.Tokens().Select(t => (t.Id, t.Status)).Should().BeEquivalentTo(before);
    }

    public static async Task<TimeSpan> RevokingManyTokensOfOneSubject(string? sqlServer, int count)
    {
        await using var host = await IdentityHost.StartAsync(sqlServer);
        await using (var scope = host.Scope())
        using (IamProtocolScope.Begin())
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            db.AddRange(Enumerable.Range(0, count).Select(_ => new OpenIddictEntityFrameworkCoreToken
            {
                Subject = "bulk-subject",
                Status = Statuses.Valid,
                Type = "refresh_token",
                CreationDate = DateTime.UtcNow,
                ExpirationDate = DateTime.UtcNow.AddDays(1)
            }));
            await db.SaveChangesAsync();
        }

        var clock = Stopwatch.StartNew();
        IdentityHost.Ok(await host.Operation(async s => await Tokens(s).RevokeBySubjectAsync("bulk-subject")));
        clock.Stop();

        host.Tokens().Should().HaveCount(count).And.OnlyContain(t => t.Status == Statuses.Revoked);
        return clock.Elapsed;
    }

    /// <summary>The flows and the protocol's own revocation on the provider.</summary>
    public static async Task ProtocolFlowsWork(string? sqlServer)
    {
        await using var host = await IdentityHost.StartAsync(sqlServer);
        await host.CreateUserAsync("alice");

        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);
        var tokens = await host.AuthorizationCodeAsync("alice");
        var rotated = await host.RefreshAsync(tokens.RefreshToken);
        rotated.Status.Should().Be(HttpStatusCode.OK, rotated.Body.ToString());
        var revoked = await host.Client.PostAsync("/connect/revoke",
            IdentityHost.Form(("client_id", IdentityHost.WebClient), ("token", rotated.RefreshToken)));
        revoked.StatusCode.Should().Be(HttpStatusCode.OK, await revoked.Content.ReadAsStringAsync());
        (await host.RefreshAsync(rotated.RefreshToken)).Error.Should().Be("invalid_grant");
        host.Spy.Bulk().Should().BeEmpty();
    }

    /// <summary>A protocol-state change that leaves the concurrency token of the stored row different.</summary>
    private static async Task TouchAsync(IdentityHost host, string tokenId)
    {
        await using var scope = host.Scope();
        using (IamProtocolScope.Begin())
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            var token = await db.Set<OpenIddictEntityFrameworkCoreToken>().SingleAsync(t => t.Id == tokenId);
            token.ConcurrencyToken = Guid.NewGuid().ToString();
            await db.SaveChangesAsync();
        }
    }

    private static async Task SeedExpiredAsync(IdentityHost host, int tokens)
    {
        await using var scope = host.Scope();
        using (IamProtocolScope.Begin())
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            var created = DateTime.UtcNow.AddDays(-30);
            var authorization = new OpenIddictEntityFrameworkCoreAuthorization
            {
                Subject = "expired",
                Status = Statuses.Revoked,
                Type = AuthorizationTypes.AdHoc,
                CreationDate = created
            };
            db.Add(authorization);
            db.AddRange(Enumerable.Range(0, tokens).Select(_ => new OpenIddictEntityFrameworkCoreToken
            {
                Authorization = authorization,
                Subject = "expired",
                Status = Statuses.Valid,
                Type = "refresh_token",
                CreationDate = created,
                ExpirationDate = created.AddDays(1)
            }));
            await db.SaveChangesAsync();
        }
    }
}
