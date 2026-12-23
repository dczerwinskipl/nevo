using NEvo.Audit;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Identity;

/// <summary>An account without any credential data.</summary>
public sealed record AccountDto(string AccountId, string? UserName, string? Email, bool IsDeactivated, bool IsLockedOut, bool MfaEnabled);

/// <summary>Accounts ordered by id, <see cref="Take"/> at most 500 (<c>iam.accounts.read</c>).</summary>
[RequirePermission<ReadAccounts>]
public sealed record ListAccounts(int Skip = 0, int Take = 100) : Query<IReadOnlyList<AccountDto>>;

/// <summary>One account (<c>iam.accounts.read</c>).</summary>
[RequirePermission<ReadAccounts>]
public sealed record GetAccount(string AccountId) : Query<AccountDto>;

// Audited, so that a denied read is recorded once like a denied command; a successful read records nothing.
[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ListAccountsHandler(IamReadSide reads, TimeProvider clock) : IQueryHandler<ListAccounts, IReadOnlyList<AccountDto>>
{
    internal const string Operation = "iam.accounts.list";

    public Task<Either<Exception, IReadOnlyList<AccountDto>>> HandleAsync(ListAccounts query, IMessageContext messageContext, CancellationToken cancellationToken)
        => reads.ReadAsync<IReadOnlyList<AccountDto>>(ReadAccounts.Descriptor, async db =>
        {
            var page = await db.Set<IamUser>().OrderBy(u => u.Id)
                .Skip(Math.Max(query.Skip, 0)).Take(Math.Clamp(query.Take, 0, 500))
                .ToListAsync(cancellationToken);
            var now = clock.GetUtcNow();
            return [.. page.Select(u => AccountDtos.Of(u, now))];
        }, cancellationToken);
}

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class GetAccountHandler(IamReadSide reads, TimeProvider clock) : IQueryHandler<GetAccount, AccountDto>
{
    internal const string Operation = "iam.accounts.get";

    public async Task<Either<Exception, AccountDto>> HandleAsync(GetAccount query, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        var id = Check.Null(query).AccountId;
        var result = await reads.ReadAsync(ReadAccounts.Descriptor,
            db => db.Set<IamUser>().Where(u => u.Id == id).ToListAsync(cancellationToken), cancellationToken);
        return result.Bind<AccountDto>(users => users is [var user]
            ? AccountDtos.Of(user, clock.GetUtcNow())
            : new ResourceNotFoundException($"Account '{id}' does not exist."));
    }
}

internal static class AccountDtos
{
    public static AccountDto Of(IamUser user, DateTimeOffset now)
        => new(user.Id, user.UserName, user.Email, user.IsDeactivated, user.LockoutEnabled && user.LockoutEnd > now, user.TwoFactorEnabled);
}
