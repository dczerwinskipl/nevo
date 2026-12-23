using NEvo.Audit;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Transactions;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity;

/// <summary>An OAuth client without its secret. <see cref="Type"/> is <c>confidential</c> or <c>public</c>.</summary>
public sealed record ClientDto(
    string ClientId, string? DisplayName, string? Type, IReadOnlyList<string> GrantTypes, IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> PostLogoutRedirectUris, IReadOnlyList<string> Scopes);

/// <summary>Clients ordered by client id, <see cref="Take"/> at most 500 (<c>iam.clients.manage</c>).</summary>
[RequirePermission<ManageClients>]
public sealed record ListClients(int Skip = 0, int Take = 100) : Query<IReadOnlyList<ClientDto>>;

// Audited, so that a denied read is recorded once like a denied command; a successful read records nothing.
[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ListClientsHandler(IamReadSide reads) : IQueryHandler<ListClients, IReadOnlyList<ClientDto>>
{
    internal const string Operation = "iam.clients.list";

    public Task<Either<Exception, IReadOnlyList<ClientDto>>> HandleAsync(ListClients query, IMessageContext messageContext, CancellationToken cancellationToken)
        => reads.ReadAsync<IReadOnlyList<ClientDto>>(ManageClients.Descriptor, async db =>
        {
            var page = await db.Set<OpenIddictEntityFrameworkCoreApplication>().OrderBy(a => a.ClientId)
                .Skip(Math.Max(Check.Null(query).Skip, 0)).Take(Math.Clamp(query.Take, 0, 500))
                .ToListAsync(cancellationToken);
            return [.. page.Select(ToDto)];
        }, cancellationToken);

    private static ClientDto ToDto(OpenIddictEntityFrameworkCoreApplication application)
    {
        var permissions = Values(application.Permissions);
        return new ClientDto(
            application.ClientId!,
            application.DisplayName,
            application.ClientType,
            Prefixed(permissions, Permissions.Prefixes.GrantType),
            Values(application.RedirectUris),
            Values(application.PostLogoutRedirectUris),
            Prefixed(permissions, Permissions.Prefixes.Scope));
    }

    // OpenIddict stores these collections as JSON arrays.
    private static string[] Values(string? json) => string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];

    private static IReadOnlyList<string> Prefixed(string[] permissions, string prefix)
        => [.. permissions.Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).Select(p => p[prefix.Length..])];
}
