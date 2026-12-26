using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Clients;
using NEvo.Iam.Identity.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Identity;

/// <summary>
/// Registers an OAuth client with implicit consent (<c>iam.clients.manage</c>). With a <see cref="Secret"/> it is confidential. A
/// client id that already has grants (as <c>service:&lt;clientId&gt;</c>) needs an actor who holds them.
/// </summary>
[RequirePermission<ManageClients>]
public sealed record RegisterClient(
    string ClientId, string DisplayName, string? Secret, IReadOnlyList<string> GrantTypes, IReadOnlyList<string>? RedirectUris,
    IReadOnlyList<string>? PostLogoutRedirectUris, IReadOnlyList<string>? Scopes) : Command
{
    /// <summary>Without the secret.</summary>
    public override string ToString() => $"{nameof(RegisterClient)} {{ ClientId = {ClientId} }}";
}

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RegisterClientHandler(
    IamClientWrites clients, AntiEscalationGuard guard, PrincipalGuard principals, IamIdentityRegistration identity,
    OpenIddict.Abstractions.IOpenIddictApplicationManager applications) : ICommandHandler<RegisterClient>
{
    internal const string Operation = "iam.clients.register";

    public async Task<Either<Exception, Unit>> HandleAsync(RegisterClient message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageClients.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((ClientValidation.ClientId(message.ClientId)
             ?? (message.Secret is null ? null : ClientValidation.Secret(message.Secret))) is { } invalid)
        {
            return invalid;
        }

        if (string.IsNullOrWhiteSpace(message.DisplayName) || message.DisplayName.Length > 200)
            return IamValidation.Invalid("A client needs a display name of at most 200 characters.");
        if (ClientValidation.Uris(message.RedirectUris).Failed(out var redirectError, out var redirects))
            return redirectError;
        if (ClientValidation.Uris(message.PostLogoutRedirectUris).Failed(out var logoutError, out var postLogout))
            return logoutError;
        if (ClientValidation.GrantTypesOf(message.GrantTypes, message.Secret is not null, redirects.Count) is { } grantError)
            return grantError;
        var unknown = (message.Scopes ?? []).Where(s => !identity.Scopes.ContainsKey(s)).ToArray();
        if (unknown.Length > 0)
            return IamValidation.Invalid($"The scope(s) {string.Join(", ", unknown)} are not declared by this server.");

        if (await applications.FindByClientIdAsync(message.ClientId, cancellationToken) is not null)
            return IamValidation.Invalid($"Client '{message.ClientId}' is already registered.");
        if (await principals.EnsureManageableAsync(PrincipalGuard.Service, message.ClientId, cancellationToken) is { } escalation)
            return escalation;

        await clients.RegisterAsync(new ClientRegistration(message.ClientId, message.DisplayName)
        {
            Secret = message.Secret,
            GrantTypes = message.GrantTypes,
            RedirectUris = redirects,
            PostLogoutRedirectUris = postLogout,
            Scopes = message.Scopes ?? []
        }, cancellationToken);
        return Unit.Default;
    }
}
