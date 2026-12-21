using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam;

/// <summary>
/// Startup validation of the rejected IAM persistence configurations 3–7 (architecture §7b). Creates one scope and one
/// <see cref="IamDbContext"/> and does no I/O. Any failure throws <see cref="IamPersistenceConfigurationException"/> naming the
/// cause, so the host does not start.
/// </summary>
internal sealed class IamStartupValidator(IamRegistrationState state, IServiceProvider services) : IValidateOptions<IamOptions>
{
    private const string OptionsConfigurationTypeName = "Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration`1";

    public ValidateOptionsResult Validate(string? name, IamOptions options)
    {
        var errors = new List<string>();
        var descriptors = state.Services?.ToArray() ?? [];

        ValidateRegistrations(descriptors, errors);
        ValidateStore(errors);
        ValidateHandlers(errors);
        ValidateWriters(descriptors, errors);
        if (errors.Count == 0)
            ValidateInstance(errors);

        if (errors.Count > 0)
            throw new IamPersistenceConfigurationException(
                "The IAM persistence configuration is rejected:" + Environment.NewLine + string.Join(Environment.NewLine, errors));

        return ValidateOptionsResult.Success;
    }

    // Rows 3 and 7: IamDbContext registered exactly once, scoped, by UseDbContext called once, with NEvo's options.
    private void ValidateRegistrations(ServiceDescriptor[] descriptors, List<string> errors)
    {
        if (state.UseDbContextCalls == 0)
            errors.Add("[3] IamDbContext is missing: call IamBuilder.UseDbContext exactly once.");
        if (state.UseDbContextCalls > 1)
            errors.Add($"[7] IamBuilder.UseDbContext was called {state.UseDbContextCalls} times; it must be called exactly once.");
        if (state.UseDbContextCalls == 0)
            return;

        var contexts = descriptors.Where(d => d.ServiceType == typeof(IamDbContext)).ToArray();
        if (contexts.Length == 0)
            errors.Add("[3] IamDbContext is not registered: its registration was removed.");
        else if (contexts.Length > 1)
            errors.Add($"[3] IamDbContext is registered {contexts.Length} times; only IamBuilder.UseDbContext registers it.");
        else if (contexts[0].Lifetime != ServiceLifetime.Scoped)
            errors.Add($"[3] IamDbContext is registered as {contexts[0].Lifetime}; it must be Scoped.");
        else if (!ReferenceEquals(contexts[0], state.ContextDescriptor))
            errors.Add($"[3] IamDbContext was replaced after IamBuilder.UseDbContext; the replacement is not enlisted under '{IamPersistence.StoreKey}'.");

        var options = descriptors.Where(d => d.ServiceType == typeof(DbContextOptions<IamDbContext>)).ToArray();
        if (options.Length != 1 || !ReferenceEquals(options[0], state.OptionsDescriptor))
            errors.Add("[7] The IamDbContext options were replaced or registered again after IamBuilder.UseDbContext.");

        if (descriptors.Any(d => d.ServiceType is { IsGenericType: true } type
                && type.GetGenericTypeDefinition().FullName == OptionsConfigurationTypeName
                && type.GetGenericArguments()[0] == typeof(IamDbContext)))
            errors.Add("[7] Additional IamDbContext options configuration (AddDbContext/ConfigureDbContext) conflicts with IamBuilder.UseDbContext.");
    }

    // Rows 3 and 4: the store registry holds exactly IamDbContext under "nevo-iam" and no shared-connection factory.
    private void ValidateStore(List<string> errors)
    {
        if (state.UseDbContextCalls == 0)
            return;

        var store = services.GetService<EfStoreRegistry>()?.Find(IamPersistence.StoreKey);
        if (store is null || !store.ContextTypes.Contains(typeof(IamDbContext)))
        {
            errors.Add($"[3] IamDbContext is not registered with the transaction coordinator under '{IamPersistence.StoreKey}'.");
            return;
        }

        foreach (var other in store.ContextTypes.Where(t => t != typeof(IamDbContext)))
            errors.Add($"[4] DbContext '{other.FullName}' is registered under '{IamPersistence.StoreKey}'; only IamDbContext owns that store.");
        if (store.ConnectionFactory is not null)
            errors.Add($"[4] A shared-connection factory is registered under '{IamPersistence.StoreKey}'; IamDbContext owns its connection and transaction.");
    }

    // Row 4: an IAM handler with [Transactional] on another store key.
    private void ValidateHandlers(List<string> errors)
    {
        foreach (var handler in state.Handlers.HandlerTypes)
        {
            var declared = new List<(string Where, TransactionalAttribute Attribute)>();
            if (handler.GetCustomAttribute<TransactionalAttribute>() is { } onType)
                declared.Add((handler.FullName!, onType));

            foreach (var method in handler.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttribute<TransactionalAttribute>() is { } onMethod)
                    declared.Add(($"{handler.FullName}.{method.Name}", onMethod));
            }

            foreach (var (where, attribute) in declared.Where(d => !string.Equals(d.Attribute.StoreKey, IamPersistence.StoreKey, StringComparison.Ordinal)))
                errors.Add($"[4] IAM handler '{where}' declares [Transactional] on store '{attribute.StoreKey ?? "(default)"}'; IAM handlers use '{IamPersistence.StoreKey}'.");
        }
    }

    // Row 5: only the built-in audit writers.
    private void ValidateWriters(ServiceDescriptor[] descriptors, List<string> errors)
    {
        Check(typeof(IIamAuditWriter), state.AuditWriterDescriptor);
        Check(typeof(IIamFailureAuditWriter), state.FailureWriterDescriptor);

        void Check(Type service, ServiceDescriptor? own)
        {
            var registered = descriptors.Where(d => d.ServiceType == service).ToArray();
            if (registered.Length != 1 || !ReferenceEquals(registered[0], own))
                errors.Add($"[5] {service.Name} was replaced or decorated; only the built-in writer is supported.");
        }
    }

    // Rows 3 and 6: one scope, two resolutions return the same enlisted instance on a relational provider (no I/O).
    private void ValidateInstance(List<string> errors)
    {
        if (state.UseDbContextCalls == 0)
            return;

        // EfConnectionScope is IAsyncDisposable only; it holds no connection here (no I/O), so disposal completes synchronously.
        var scope = services.CreateAsyncScope();
        try
        {
            ValidateInstance(scope.ServiceProvider, errors);
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void ValidateInstance(IServiceProvider scoped, List<string> errors)
    {
        IamDbContext first;
        try
        {
            first = scoped.GetRequiredService<IamDbContext>();
            if (!ReferenceEquals(first, scoped.GetRequiredService<IamDbContext>()))
                errors.Add("[3] Two resolutions of IamDbContext in one scope returned different instances; it must be Scoped.");
        }
        catch (Exception exception)
        {
            errors.Add($"[3] IamDbContext cannot be resolved: {exception.Message}");
            return;
        }

        if (first.EnlistedStoreKey != IamPersistence.StoreKey)
            errors.Add($"[3] IamDbContext is not enlisted under '{IamPersistence.StoreKey}'.");

        bool relational;
        try
        {
            relational = first.Database.IsRelational();
        }
        catch (InvalidOperationException)
        {
            relational = false;
        }

        if (!relational)
            errors.Add("[6] IamDbContext needs a relational provider; non-relational or unconfigured persistence (for example InMemory) is not supported.");
    }
}
