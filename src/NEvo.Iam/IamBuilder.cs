using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Iam.Operations;
using NEvo.Iam.Persistence;

namespace NEvo.Iam;

/// <summary>Configures NEvo.Iam (<c>AddNevoIam</c>).</summary>
public sealed class IamBuilder
{
    internal IamBuilder(IServiceCollection services, IamRegistrationState state)
    {
        Services = services;
        State = state;
    }

    internal IServiceCollection Services { get; }

    internal IamRegistrationState State { get; }

    /// <summary>
    /// The single IAM persistence boundary (DEC-18): registers <see cref="IamDbContext"/> (scoped), the coordinator store
    /// <see cref="IamPersistence.StoreKey"/>, enlistment of every instance, a read-only <c>IDbContextFactory&lt;IamDbContext&gt;</c>
    /// and the IAM guards. The host chooses a relational provider, its connection and options; the database may be separate
    /// from business data. Must be called exactly once: a second call fails startup with
    /// <see cref="IamPersistenceConfigurationException"/>.
    /// </summary>
    public IamBuilder UseDbContext(Action<DbContextOptionsBuilder> configure)
    {
        Check.Null(configure);
        State.UseDbContextCalls++;
        if (State.UseDbContextCalls == 1)
            IamPersistenceRegistration.Register(Services, State, configure);
        return this;
    }

    /// <summary>Marks <typeparamref name="THandler"/> as an IAM handler running the IAM operation <paramref name="operation"/>.</summary>
    internal IamBuilder AddOperationHandler<THandler>(string operation)
    {
        State.Handlers.Add(typeof(THandler), Check.NullOrEmpty(operation));
        return this;
    }
}

/// <summary>Registration-time state of one <c>AddNevoIam</c> composition (startup validation reads it).</summary>
internal sealed class IamRegistrationState
{
    public int UseDbContextCalls { get; set; }

    public ServiceDescriptor? OptionsDescriptor { get; set; }

    public ServiceDescriptor? ContextDescriptor { get; set; }

    public ServiceDescriptor? AuditWriterDescriptor { get; set; }

    public ServiceDescriptor? FailureWriterDescriptor { get; set; }

    public IamHandlerRegistry Handlers { get; } = new();

    public IServiceCollection? Services { get; set; }
}
