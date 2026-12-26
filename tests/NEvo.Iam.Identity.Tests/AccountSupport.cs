using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using LanguageExt;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Iam.Management;

namespace NEvo.Iam.Identity.Tests;

/// <summary>A clock that runs with the system clock and can be moved ahead.</summary>
public sealed class ShiftedClock : TimeProvider
{
    private TimeSpan _shift;

    public void Advance(TimeSpan by) => _shift += by;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _shift;
}

public sealed class SentResets : IEmailSender<IamUser>
{
    public ConcurrentQueue<(string UserId, string Token)> Sent { get; } = new();

    public Task SendPasswordResetCodeAsync(IamUser user, string email, string resetCode)
    {
        Sent.Enqueue((user.Id, resetCode));
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(IamUser user, string email, string resetLink) => throw new NotSupportedException();

    public Task SendConfirmationLinkAsync(IamUser user, string email, string confirmationLink) => throw new NotSupportedException();
}

/// <summary>An authenticator application: RFC 6238 with the key of the enrollment.</summary>
public static class Totp
{
    /// <summary>
    /// The code shown now or, <paramref name="stepsAhead"/> times 30 seconds later: a code is accepted once, so a test that needs
    /// another one takes the next. Identity accepts codes of up to two steps ahead.
    /// </summary>
    public static string Code(string base32Key, int stepsAhead = 0)
    {
        var bits = string.Concat(base32Key.TrimEnd('=').Select(c => Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 + stepsAhead);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0f;
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset)) & 0x7fffffff;
        return (value % 1_000_000).ToString("D6");
    }

    /// <summary>A code of no time step that is accepted now.</summary>
    public static string Wrong(string base32Key) => Code(base32Key) == "000000" ? "111111" : "000000";
}

/// <summary>Holds the first two saves that change the user token <paramref name="name"/> until both arrived, so that both have read its old value.</summary>
public sealed class TokenWriteBarrier(string name) : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;
    private volatile bool _armed;

    public int Arrived => Volatile.Read(ref _arrived);

    public void Arm() => _armed = true;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (_armed && eventData.Context!.ChangeTracker.Entries<IdentityUserToken<string>>()
                .Any(e => e.State != EntityState.Unchanged && e.Entity.Name == name))
        {
            if (Interlocked.Increment(ref _arrived) == 2)
                _both.SetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }

        return result;
    }
}

/// <summary>Calls the account services as requests of one browser: each call a new scope and HTTP context, cookies kept.</summary>
public sealed class Browser(IdentityHost host)
{
    public const string Application = ".AspNetCore.Identity.Application";
    public const string TwoFactor = "Identity.TwoFactorUserId";
    public const string Enrollment = "Nevo.Iam.MfaEnrollment";

    public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);

    /// <summary>The <c>Set-Cookie</c> headers of the last call.</summary>
    public IReadOnlyList<string> Written { get; private set; } = [];

    public string Header => string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}"));

    public async Task<T> CallAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = host.Scope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "https";
        context.Request.Headers.Cookie = Header;
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = context;
        try
        {
            return await work(scope.ServiceProvider);
        }
        finally
        {
            Written = context.Response.Headers.SetCookie.Select(c => c!).ToList();
            foreach (var cookie in Written)
            {
                var pair = cookie.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0)
                    Cookies.Remove(pair[0]);
                else
                    Cookies[pair[0]] = pair[1];
            }

            accessor.HttpContext = null;
        }
    }

    public Task<Either<Exception, IamSignInResult>> PasswordAsync(string user, string password = IdentityHost.Password)
        => CallAsync(s => s.GetRequiredService<IIamSignInService>().PasswordSignInAsync(user, password, false, default));

    public Task<Either<Exception, IamSignInResult>> SecondFactorAsync(string code)
        => CallAsync(s => s.GetRequiredService<IIamSignInService>().TwoFactorSignInAsync(code, false, default));

    public Task<Either<Exception, T>> SelfAsync<T>(Func<IIamAccountSelfService, Task<Either<Exception, T>>> work)
        => CallAsync(s => work(s.GetRequiredService<IIamAccountSelfService>()));

    public Task<Either<Exception, MfaEnrollment>> BeginAsync(string? authorization = null)
        => SelfAsync(a => a.BeginMfaEnrollmentAsync(authorization, default));

    public Task<Either<Exception, IReadOnlyList<string>>> CompleteAsync(string code)
        => SelfAsync(a => a.CompleteMfaEnrollmentAsync(code, default));

    /// <summary>Enrolls the signed-in (or enrolling) account; returns the authenticator key and the recovery codes.</summary>
    public async Task<(string Key, IReadOnlyList<string> Recovery)> EnrollAsync(string? authorization = null)
    {
        var enrollment = AccountHost.Value(await BeginAsync(authorization));
        var codes = AccountHost.Value(await CompleteAsync(Totp.Code(enrollment.SharedKey)));
        return (enrollment.SharedKey, codes);
    }
}

/// <summary>Posts the reference UI's forms like a browser: antiforgery token and cookies.</summary>
public sealed class FormClient(HttpClient client)
{
    public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);

    public async Task<(HttpResponseMessage Response, string Body)> GetAsync(string path)
        => await SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    public Task<(HttpResponseMessage Response, string Body)> PostAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Post, path));

    /// <summary>Posts the form of <paramref name="page"/>: its hidden fields plus <paramref name="fields"/>.</summary>
    public Task<(HttpResponseMessage Response, string Body)> SubmitAsync(string page, params (string Key, string Value)[] fields)
        => SendAsync(LoginPage.Read(page).Submit(fields));

    private async Task<(HttpResponseMessage, string)> SendAsync(HttpRequestMessage request)
    {
        if (Cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var written))
        {
            foreach (var cookie in written)
            {
                var pair = cookie.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0)
                    Cookies.Remove(pair[0]);
                else
                    Cookies[pair[0]] = pair[1];
            }
        }

        return (response, await response.Content.ReadAsStringAsync());
    }
}

public static class AccountHost
{
    public static T Value<T>(Either<Exception, T> result)
        => result.Match(v => v, e => throw new Xunit.Sdk.XunitException(e.ToString()));

    public static string Refusal<T>(Either<Exception, T> result)
        => result.Match(
            _ => throw new Xunit.Sdk.XunitException("The operation succeeded."),
            e => string.Join(",", e.Should().BeOfType<IamAccountOperationException>().Which.Errors));

    /// <summary>Grants a permission directly, so the account's effective access contains it.</summary>
    public static async Task GrantAsync(this IdentityHost host, string userId, string permission)
        => IdentityHost.Ok(await host.Operation(async services =>
        {
            var db = services.GetRequiredService<IamDbContext>();
            db.Add(new DirectGrantEntity
            {
                GrantId = Guid.NewGuid(),
                SubjectKind = "user",
                SubjectId = userId,
                PermissionId = permission,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }));

    public static async Task<string> AuthorizeEnrollmentAsync(this IdentityHost host, string userId)
    {
        await using var scope = host.Scope();
        return Value(await scope.ServiceProvider.GetRequiredService<IIamMfaEnrollmentAuthorization>().CreateCodeAsync(userId, default));
    }
}
