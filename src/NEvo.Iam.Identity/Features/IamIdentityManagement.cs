using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Iam.Features;
using NEvo.Messaging.Handling;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Identity.Features;

/// <summary>
/// The account and client management slices (architecture §7a): one file under <c>Features/</c> per command or query, with its
/// handler. Their permissions join <c>iam-administrator</c>.
/// </summary>
internal static class IamIdentityManagement
{
    private static readonly Type[] CommandHandlers =
    [
        typeof(CreateAccountHandler), typeof(DeactivateAccountHandler), typeof(ReactivateAccountHandler), typeof(DeleteAccountHandler),
        typeof(ResetAccountPasswordHandler), typeof(ResetAccountMfaHandler), typeof(IssueMfaEnrollmentCodeHandler),
        typeof(RevokeAccountSessionsHandler),
        typeof(RegisterClientHandler), typeof(ChangeClientRedirectUrisHandler), typeof(RotateClientSecretHandler), typeof(DeleteClientHandler)
    ];

    private static readonly Type[] QueryHandlers = [typeof(ListAccountsHandler), typeof(GetAccountHandler), typeof(GetOwnProfileHandler), typeof(ListClientsHandler)];

    public static void Register(IServiceCollection services)
    {
        var state = services.FirstOrDefault(d => d.ServiceType == typeof(IamRegistrationState))?.ImplementationInstance as IamRegistrationState
                    ?? throw new InvalidOperationException("AddNevoIam must be called before AddNevoIamIdentity.");

        new IamBuilder(services, state)
            .AddManagementPermission<ReadAccounts>()
            .AddManagementPermission<ManageAccounts>()
            .AddManagementPermission<ManageClients>();
        foreach (var handler in CommandHandlers)
            state.Handlers.Add(handler);

        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var handler in CommandHandlers.Concat(QueryHandlers))
                o.Handlers.Add(handler);
        });
        services.TryAddScoped<PrincipalGuard>();
        services.TryAddScoped<AccountAccess>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExecutionLifecycleObserver, PasswordSetupDelivery>());
    }
}
