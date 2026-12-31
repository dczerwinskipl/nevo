using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Transactions;

namespace NEvo.Booking.Operations;

internal sealed record OperationResult(bool Replayed, string? Version);

internal sealed class OperationRunner<TContext>(
    TContext db, IServiceScopeFactory scopes, ICurrentIdentity identity, TimeProvider clock, IOptions<Retention> retention,
    ITransactionalExecutor transactions, ICommandDispatcher dispatcher, CurrentOperation current) where TContext : DbContext
{
    internal async Task<OperationResult> RunAsync<T>(
        T command, Guid? hotel, Func<Guid, CancellationToken, Task<bool>> allowed, CancellationToken ct)
        where T : Command, IUserOperation
    {
        var caller = identity.Identity.Effective!;
        var user = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { caller.Kind.ToString(), caller.Id })));
        var id = command.OperationId;
        var rows = db.Set<UserOperation>().Where(x => x.UserId == user && x.OperationId == id);
        var record = await rows.AsNoTracking().SingleOrDefaultAsync(ct);
        if (hotel is null && (record is null || !await allowed(record.HotelId, ct)))
            throw new ResourceNotFoundException("Entity not found.");

        var now = clock.GetUtcNow();
        var issued = DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(id.ToString("N")[..12], 16));
        if (issued > now.AddDays(1) || issued > DateTimeOffset.MaxValue - retention.Value.Duration)
            throw new ArgumentOutOfRangeException(nameof(command.OperationId));
        var expires = record?.ExpiresAt ?? issued + retention.Value.Duration;
        if (now >= expires)
            throw new MessageRefusedException("operation.expired", "This operation is too old.");

        var fingerprint = Fingerprint(command);
        if (record is null)
        {
            record = new UserOperation
            {
                UserId = user, OperationId = id, HotelId = hotel!.Value, Fingerprint = fingerprint,
                AcceptedAt = now, ExpiresAt = (issued > now ? issued : now) + retention.Value.Duration
            };
            // A separate save commits the key even when dispatch later rolls back.
            await using var scope = scopes.CreateAsyncScope();
            var acceptance = scope.ServiceProvider.GetRequiredService<TContext>();
            acceptance.Add(record);
            try
            {
                await acceptance.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                var winner = await rows.AsNoTracking().SingleOrDefaultAsync(ct);
                if (winner is null)
                    throw;
                record = winner;
            }
        }

        if (record.Fingerprint != fingerprint)
            throw new MessageRefusedException("operation.reused", "This identity belongs to a different request.");
        if (record.State != Outcome.Open)
            return Answer(record);
        if (hotel is null)
            throw new ResourceNotFoundException("Entity not found.");

        var open = rows.Where(x => x.State == Outcome.Open);
        var result = await transactions.ExecuteAsync<OperationResult>(async token =>
        {
            // Updating even to the same value serializes contenders until the transaction ends.
            try
            {
                if (await open.ExecuteUpdateAsync(s => s.SetProperty(x => x.State, Outcome.Open), token) == 0)
                    return Answer(await rows.AsNoTracking().SingleAsync(token));
            }
            catch (DbException error)
            {
                // A failed lock acquisition precedes all business effects.
                return new TimeoutException("The operation lock could not be acquired.", error);
            }

            var dispatched = await dispatcher.DispatchAsync(command with { Id = Guid.NewGuid(), CreatedAt = clock.GetUtcNow().UtcDateTime }, token);
            if (dispatched.IsLeft)
                return dispatched.Match(_ => throw new InvalidOperationException(), error => error);

            var version = current.Version;
            if (await open.ExecuteUpdateAsync(s => s.SetProperty(x => x.State, Outcome.Done)
                    .SetProperty(x => x.Version, version), token) != 1)
                throw new InvalidOperationException("The locked operation disappeared.");
            return new OperationResult(false, version?.ToString("N"));
        }, ct);

        if (result.IsRight)
            return result.Match(value => value, error => throw error);
        var failure = result.Match(_ => throw new InvalidOperationException(), error => error);
        if (failure is not MessageRefusedException refusal)
            throw failure;

        // Dispatch has rolled back. Never flush its tracked changes when recording the refusal.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var clean = scopes.CreateAsyncScope();
        var store = clean.ServiceProvider.GetRequiredService<TContext>();
        var own = store.Set<UserOperation>().Where(x => x.UserId == user && x.OperationId == id);
        if (await own.Where(x => x.State == Outcome.Open).ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.State, Outcome.Refused).SetProperty(x => x.Code, refusal.Code), timeout.Token) == 1)
            throw refusal;
        return Answer(await own.SingleAsync(timeout.Token));
    }

    private static OperationResult Answer(UserOperation row) => row.State == Outcome.Done
        ? new(true, row.Version?.ToString("N"))
        : throw new MessageRefusedException(row.Code!, row.Code!);

    private static string Fingerprint<T>(T command) where T : Command
    {
        var fields = JsonSerializer.SerializeToNode(command)!.AsObject();
        fields.Remove(nameof(Command.Id));
        fields.Remove(nameof(Command.CreatedAt));
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { typeof(T).FullName, fields })));
    }
}
