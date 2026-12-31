using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NEvo.Booking.Operations;

public interface IUserOperation { Guid OperationId { get; } }

public interface IVersionedOperation : IUserOperation { string Version { get; } }

public sealed class CurrentOperation
{
    internal Guid? Version { get; private set; }

    public void Made(Guid version) => Version = version;
}

internal enum Outcome { Open, Done, Refused }

internal sealed class UserOperation
{
    public required string UserId { get; init; }
    public Guid OperationId { get; init; }
    public required string Fingerprint { get; init; }
    public Guid HotelId { get; init; }
    public Outcome State { get; set; }
    public string? Code { get; set; }
    public Guid? Version { get; set; }
    public DateTimeOffset AcceptedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

public static class UserOperationsModel
{
    public static ModelBuilder ApplyUserOperations(this ModelBuilder model)
    {
        model.Entity<UserOperation>(row =>
        {
            row.ToTable("UserOperations");
            row.HasKey(x => new { x.UserId, x.OperationId });
            row.Property(x => x.UserId).HasMaxLength(64);
            row.Property(x => x.Fingerprint).HasMaxLength(64);
            row.Property(x => x.State).HasConversion<string>().HasMaxLength(10);
            row.Property(x => x.ExpiresAt).HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
            row.HasIndex(x => x.ExpiresAt);
        });
        return model;
    }
}

internal sealed class Retention
{
    public TimeSpan Duration { get; set; } = TimeSpan.FromDays(7);
}

public static class UserOperationsServices
{
    public static IServiceCollection AddUserOperations<TContext>(this IServiceCollection services) where TContext : DbContext
    {
        services.AddOptions<Retention>().Configure<IConfiguration>((options, config) =>
            {
                if (config["UserOperations:Duration"] is { } duration)
                    options.Duration = TimeSpan.Parse(duration, System.Globalization.CultureInfo.InvariantCulture);
            })
            .Validate(options => options.Duration > TimeSpan.FromDays(1)).ValidateOnStart();
        services.AddScoped<CurrentOperation>();
        services.AddScoped<OperationRunner<TContext>>();
        return services.AddHostedService<OperationCleanup<TContext>>();
    }
}

internal sealed class OperationCleanup<TContext>(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<OperationCleanup<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CleanAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Cleaning expired user operations failed.");
            }
        }
    }

    internal async Task CleanAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var cutoff = clock.GetUtcNow().AddHours(-1);
        var expired = db.Set<UserOperation>().Where(row => row.ExpiresAt < cutoff).OrderBy(row => row.ExpiresAt);
        while (await expired.Take(500).ExecuteDeleteAsync(ct) == 500)
        {
            ct.ThrowIfCancellationRequested();
        }
    }
}
