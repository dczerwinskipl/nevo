using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;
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
    /// and the NEvo.Audit.EntityFramework log of that store with the IAM rules. The host chooses a relational provider, its connection and options; the database may be separate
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

    /// <summary>
    /// Registers an application role template (G2). Startup sync creates an editable role with the template id once, only when no
    /// role has that template id; a later change of the template becomes an audited proposal, never a silent change.
    /// </summary>
    public IamBuilder AddRoleTemplate(string templateId, string displayName, Action<LocalRoleBuilder> permissions)
    {
        Check.NullOrEmpty(templateId);
        Check.NullOrEmpty(displayName);
        Check.Null(permissions);
        var role = new LocalRoleBuilder(templateId);
        permissions(role);
        State.Definitions.AddTemplate(new RoleTemplate(templateId, displayName, role.Permissions.ToArray(), IsSystem: false));
        return this;
    }

    /// <summary>
    /// For NEvo.Iam modules only (<c>NEvo.Iam.Identity</c>): declares an IAM management permission. It joins the system role
    /// <c>iam-administrator</c> and is identified as a management (not business) permission. The definition must be unscoped
    /// and defined in an IAM assembly; register it with authorization as well.
    /// </summary>
    internal IamBuilder AddManagementPermission<TPermission>() where TPermission : IPermissionDefinition
    {
        State.Definitions.AddManagementPermission<TPermission>();
        return this;
    }

    /// <summary>
    /// Marks <typeparamref name="THandler"/> as an IAM handler. The handler carries <c>[Audited("operation")]</c> (NEvo.Messaging.Audit)
    /// and <c>[Transactional(StoreKey = IamPersistence.StoreKey)]</c>; this registration lets startup validation (row 4) check the store key.
    /// </summary>
    internal IamBuilder AddOperationHandler<THandler>()
    {
        State.Handlers.Add(typeof(THandler));
        return this;
    }

    /// <summary>
    /// Protocol-state entity type (an OpenIddict token or authorization entity): its changes inside an IAM operation do not count
    /// toward completeness (<c>IgnoreChangesOf</c>). It admits nothing; the protocol exemption admits by the entity annotation.
    /// Call after <see cref="UseDbContext"/>.
    /// </summary>
    internal IamBuilder IgnoreChangesOf<TEntity>() where TEntity : class
    {
        (State.Log ?? throw new IamPersistenceConfigurationException("IamBuilder.UseDbContext must be called before IgnoreChangesOf.")).IgnoreChangesOf<TEntity>();
        return this;
    }
}

/// <summary>Registration-time state of one <c>AddNevoIam</c> composition (startup validation reads it).</summary>
internal sealed class IamRegistrationState
{
    public int UseDbContextCalls { get; set; }

    public ServiceDescriptor? OptionsDescriptor { get; set; }

    public ServiceDescriptor? ContextDescriptor { get; set; }

    public System.Collections.Generic.HashSet<ServiceDescriptor> NevoOptionsConfigurations { get; set; } = [];

    public EntityFrameworkAuditLogBuilder<IamDbContext>? Log { get; set; }

    public IamHandlerRegistry Handlers { get; } = new();

    public IamDefinitions Definitions { get; } = new();

    public IServiceCollection? Services { get; set; }
}

/// <summary>The handler types registered as IAM handlers; startup validation reads them (row 4).</summary>
internal sealed class IamHandlerRegistry
{
    private readonly System.Collections.Generic.HashSet<Type> _handlers = [];

    public IReadOnlyCollection<Type> HandlerTypes
    {
        get { lock (_handlers) { return [.. _handlers]; } }
    }

    public void Add(Type handlerType)
    {
        lock (_handlers) { _handlers.Add(handlerType); }
    }
}
