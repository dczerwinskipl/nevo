using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam;

/// <summary>The permission catalog (<c>iam.catalog.read</c>).</summary>
[RequirePermission<ReadCatalog>]
public sealed record GetCatalog() : Query<CatalogDto>;

public sealed record CatalogDto(IReadOnlyList<CatalogPermissionDto> Permissions);

/// <summary>A catalog entry; <see cref="Version"/> is the descriptor hash, <see cref="Status"/> is <c>Active</c> or <c>Missing</c>.</summary>
public sealed record CatalogPermissionDto(
    string Source, string Permission, string DisplayName, string? Group, IReadOnlyList<string> Dimensions, string Version, string Status);

internal sealed class GetCatalogHandler(IamReadSide reads) : IQueryHandler<GetCatalog, CatalogDto>
{
    private readonly IamReadSide _reads = Check.Null(reads);

    public Task<Either<Exception, CatalogDto>> HandleAsync(GetCatalog query, IMessageContext messageContext, CancellationToken cancellationToken)
        => _reads.ReadAsync<CatalogDto>(ReadCatalog.Descriptor, async db =>
        {
            var rows = await db.Set<CatalogPermission>().ToListAsync(cancellationToken);
            return new CatalogDto([.. rows
                .OrderBy(r => r.Source, StringComparer.Ordinal).ThenBy(r => r.PermissionId, StringComparer.Ordinal)
                .Select(r => new CatalogPermissionDto(r.Source, r.PermissionId, r.DisplayName, r.Group, DimensionIds(r.Dimensions), r.DescriptorHash, r.Status.ToString()))]);
        }, cancellationToken);

    private static IReadOnlyList<string> DimensionIds(string json)
        => [.. (JsonSerializer.Deserialize<JsonElement[]>(json) ?? [])
            .Select(d => d.TryGetProperty("id", out var id) ? id.GetString() : null)
            .OfType<string>()];
}
