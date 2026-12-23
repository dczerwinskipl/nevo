using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Identity.Accounts;

/// <summary>The dedicated scheme of the enrollment cookie. It is never a default scheme and no endpoint of NEvo accepts it.</summary>
internal static class IamMfaEnrollmentScheme
{
    public const string Name = "Nevo.Iam.MfaEnrollment";

    public const string UserClaim = "nevo:enrollment:user";

    public const string TicketClaim = "nevo:enrollment:ticket";
}

/// <summary>Limits the interactive account requests per remote address: sign-in, password reset and MFA.</summary>
internal sealed class IamAccountRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public IamAccountRateLimiter(IOptions<IamIdentityOptions> options)
    {
        var settings = options.Value;
        _limiter = PartitionedRateLimiter.Create<string, string>(address => RateLimitPartition.GetFixedWindowLimiter(
            address,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.AccountRequestLimit,
                Window = settings.AccountRequestWindow,
                QueueLimit = 0
            }));
    }

    public bool TryAcquire(HttpContext context)
    {
        using var lease = _limiter.AttemptAcquire(context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>The scoped services of one account operation, from the scope the transaction engine chose.</summary>
internal sealed class IamAccountScope(IServiceProvider services)
{
    public UserManager<IamUser> Users { get; } = services.GetRequiredService<UserManager<IamUser>>();

    public SignInManager<IamUser> SignIn { get; } = services.GetRequiredService<SignInManager<IamUser>>();

    public IAuditLog Log { get; } = services.GetRequiredService<IAuditLog>();

    public IamDbContext Db { get; } = services.GetRequiredService<IamDbContext>();

    /// <summary>The account as stored now: an instance the scope already tracks is reloaded.</summary>
    public async Task<IamUser?> FindAsync(string userId, CancellationToken cancellationToken)
        => await ReloadAsync(await Users.FindByIdAsync(userId), cancellationToken);

    public async Task<IamUser?> ReloadAsync(IamUser? user, CancellationToken cancellationToken)
    {
        if (user is null)
            return null;
        await Db.Entry(user).ReloadAsync(cancellationToken);
        return Db.Entry(user).State == Microsoft.EntityFrameworkCore.EntityState.Detached ? null : user;
    }

    /// <summary>Records an event of <paramref name="user"/>, who is also the actor of a successful one.</summary>
    public void Record(string action, IamUser? user, string? reason = null, AuditOutcome outcome = AuditOutcome.Succeeded)
        => Log.Record(new AuditEvent(action, user is null ? null : "user:" + user.Id)
        {
            Outcome = outcome,
            ReasonCode = reason,
            Actor = user is not null && outcome == AuditOutcome.Succeeded ? new Principal(PrincipalKind.User, user.Id) : null
        });

    public void Deny(string action, IamUser? user, string reason) => Record(action, user, reason, AuditOutcome.Denied);

    /// <summary>Counts a failed credential (Identity's lockout rules). True when the account is locked out now.</summary>
    public async Task<bool> CountFailureAsync(IamUser user)
    {
        Ensure(await Users.AccessFailedAsync(user));
        var locked = await Users.IsLockedOutAsync(user);
        if (locked)
            Deny("account.locked-out", user, "lockout");
        return locked;
    }

    public async Task<bool> CanSignInAsync(IamUser user) => !user.IsDeactivated && await SignIn.CanSignInAsync(user);

    /// <summary>A failed Identity write (for example a concurrency conflict) rolls the operation back.</summary>
    public static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new IamAccountOperationException([.. result.Errors.Select(e => e.Code)]);
    }
}

/// <summary>Runs the account operations: own transaction, committed state read from it, rate limit and request access.</summary>
internal sealed class IamAccountOperations(
    IAuditedExecutor executor, IHttpContextAccessor accessor, IamAccountRateLimiter limiter, TimeProvider clock)
{
    private static readonly TransactionPolicy Policy = new(TransactionPropagation.RequiresNew, StoreKey: IamPersistence.StoreKey);

    public TimeProvider Clock => clock;

    public HttpContext Http => accessor.HttpContext
                               ?? throw new InvalidOperationException("Account operations need an HTTP request.");

    public bool TryAcquire() => limiter.TryAcquire(Http);

    /// <summary>
    /// <c>Right</c> means this operation's own transaction committed; only then may a caller write a cookie. A refusal that must
    /// persist (a lockout counter, a denied event) is therefore returned by <paramref name="work"/> as a value.
    /// </summary>
    public async Task<Either<Exception, T>> RunAsync<T>(
        string operation, Func<IamAccountScope, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ITransactionBoundary? transaction = null;
        var result = await executor.ExecuteAsync<IServiceProvider, T>(operation, Policy, async (services, token) =>
        {
            transaction = services.GetRequiredService<ITransactionContext>().CurrentTransaction;
            return await work(new IamAccountScope(services), token);
        }, cancellationToken);

        return result.IsRight && transaction?.State != TransactionCompletionState.Committed
            ? new InvalidOperationException($"Account operation '{operation}' did not commit.")
            : result;
    }

    /// <summary>The signed-in account of the request (application cookie with a current security stamp).</summary>
    public async Task<Session?> SessionAsync()
    {
        var result = await Http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!result.Succeeded)
            return null;

        var signIn = Http.RequestServices.GetRequiredService<SignInManager<IamUser>>();
        var user = await signIn.ValidateSecurityStampAsync(result.Principal);
        return user is null
            ? null
            : new Session(user.Id, result.Properties.IsPersistent, IamMfaRequirement.UsedMfa(result.Principal));
    }

    public Task SignInAsync(IamUser user, bool persistent, bool mfa)
        => Http.RequestServices.GetRequiredService<SignInManager<IamUser>>().SignInWithClaimsAsync(
            user, persistent, mfa ? [new Claim(IamMfaRequirement.MethodClaim, IamMfaRequirement.Mfa)] : []);

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal sealed record Session(string UserId, bool Persistent, bool Mfa);
}
