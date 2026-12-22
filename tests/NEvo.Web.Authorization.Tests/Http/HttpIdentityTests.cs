using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using FluentAssertions;
using LanguageExt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Web.Authorization;
using NEvo.Authorization.Extensibility;
using Xunit;

namespace NEvo.Web.Authorization.Tests.Http;

public sealed class ExportReportsPermission : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.export", "Export reports");
}

public sealed class StubAccessProvider(Func<Either<Exception, AccessSource>> result) : IAccessProvider
{
    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        => Task.FromResult(result());
}

public class HttpIdentityTests
{
    private static ServiceProvider Build(Func<Either<Exception, AccessSource>>? access = null, Action<HttpIdentityOptions>? configure = null, bool addAccessor = false)
    {
        var services = new ServiceCollection();
        if (addAccessor)
            services.AddHttpContextAccessor();
        services.AddLogging();
        services.AddSingleton<IAccessProvider>(new StubAccessProvider(access ?? Granted));
        services.AddNevoAuthorization(b => b.AddPermission<ExportReportsPermission>().AddHttpIdentity(configure));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }

    private static Either<Exception, AccessSource> Granted()
        => new AccessSource([], [], [new Grant(ExportReportsPermission.Descriptor.Id, new Dictionary<string, ScopeConstraint>())], "r1");

    private static Either<Exception, AccessSource> Empty() => new AccessSource([], [], [], "r1");

    private static ClaimsPrincipal Claims(params (string Type, string Value)[] claims)
        => new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    private static Option<ExecutionIdentity> Resolve(ClaimsPrincipal? user, Action<HttpIdentityOptions>? configure = null)
    {
        using var provider = Build(configure: configure);
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = user is null ? null : new DefaultHttpContext { User = user };
        return provider.GetServices<IExecutionIdentitySource>().Single().TryGetIdentity();
    }

    private static Principal? Actor(Option<ExecutionIdentity> identity) => identity.Match(i => i.Actor, () => (Principal?)null);

    [Fact]
    public void Principal_kind_claim_selects_the_kind_and_sub_the_id()
    {
        Actor(Resolve(Claims(("principal_kind", "service"), ("sub", "svc-1")))).Should().Be(new Principal(PrincipalKind.Service, "svc-1"));
        Actor(Resolve(Claims(("principal_kind", "user"), ("sub", "u1"), ("client_id", "app")))).Should().Be(new Principal(PrincipalKind.User, "u1"));
    }

    [Fact]
    public void Principal_kind_claim_takes_the_id_from_client_id_when_sub_is_absent()
        => Actor(Resolve(Claims(("principal_kind", "service"), ("client_id", "app")))).Should().Be(new Principal(PrincipalKind.Service, "app"));

    [Fact]
    public void Client_credentials_token_without_sub_is_a_service()
        => Actor(Resolve(Claims(("client_id", "app")))).Should().Be(new Principal(PrincipalKind.Service, "app"));

    [Fact]
    public void Client_credentials_token_with_sub_equal_to_client_id_is_a_service()
        => Actor(Resolve(Claims(("client_id", "app"), ("sub", "app")))).Should().Be(new Principal(PrincipalKind.Service, "app"));

    [Fact]
    public void Sub_different_from_client_id_is_a_user()
        => Actor(Resolve(Claims(("client_id", "spa"), ("sub", "u1")))).Should().Be(new Principal(PrincipalKind.User, "u1"));

    [Fact]
    public void Sub_alone_is_a_user()
        => Actor(Resolve(Claims(("sub", "u1")))).Should().Be(new Principal(PrincipalKind.User, "u1"));

    [Fact]
    public void Unknown_principal_kind_value_falls_through_to_the_remaining_rules()
    {
        Actor(Resolve(Claims(("principal_kind", "system"), ("sub", "u1")))).Should().Be(new Principal(PrincipalKind.User, "u1"));
        Actor(Resolve(Claims(("principal_kind", "bogus"), ("client_id", "app")))).Should().Be(new Principal(PrincipalKind.Service, "app"));
    }

    [Fact]
    public void Custom_claim_types_are_honored()
    {
        var identity = Resolve(
            Claims(("oid", "u9"), ("azp", "app"), ("kind", "service")),
            o =>
            {
                o.SubjectClaimType = "oid";
                o.ClientIdClaimType = "azp";
                o.PrincipalKindClaimType = "kind";
            });
        Actor(identity).Should().Be(new Principal(PrincipalKind.Service, "u9"));
    }

    [Fact]
    public void No_identifying_claims_unauthenticated_or_no_context_gives_no_identity()
    {
        Resolve(Claims(("name", "x"))).IsNone.Should().BeTrue();
        Resolve(Claims(("principal_kind", "user"))).IsNone.Should().BeTrue();
        Resolve(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "u1")]))).IsNone.Should().BeTrue();
        Resolve(null).IsNone.Should().BeTrue();
    }

    [Fact]
    public void Claims_are_attached_in_memory_and_priority_is_300()
    {
        var user = Claims(("sub", "u1"));
        using var provider = Build();
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = user };
        var source = provider.GetServices<IExecutionIdentitySource>().Single();
        source.Priority.Should().Be(300);
        source.TryGetIdentity().Match(i => i.ActorClaims, () => null).Should().BeSameAs(user);
    }

    [Fact]
    public void AddHttpIdentity_works_without_a_manual_AddHttpContextAccessor()
    {
        using var provider = Build(addAccessor: false);
        provider.GetService<IHttpContextAccessor>().Should().NotBeNull();
        provider.GetServices<IExecutionIdentitySource>().Should().ContainSingle();
    }

    private static async Task<AuthorizationResult> AuthorizeAsync(ServiceProvider root, ClaimsPrincipal user)
    {
        using var scope = root.CreateScope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = user };
        var service = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        return await service.AuthorizeAsync(user, null, "nevo:perm:reports.export");
    }

    [Fact]
    public async Task Granted_permission_succeeds()
    {
        using var provider = Build(Granted);
        (await AuthorizeAsync(provider, Claims(("sub", "u1")))).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Denied_permission_fails_authorization()
    {
        using var provider = Build(Empty);
        (await AuthorizeAsync(provider, Claims(("sub", "u1")))).Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task Missing_identity_fails_authorization()
    {
        using var provider = Build(Granted);
        (await AuthorizeAsync(provider, new ClaimsPrincipal(new ClaimsIdentity()))).Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task Provider_down_never_allows()
    {
        using var provider = Build(() => new AccessResolutionException(AccessResolutionFailure.ProviderUnavailable, "down"));
        var act = async () => await AuthorizeAsync(provider, Claims(("sub", "u1")));
        await act.Should().ThrowAsync<AccessResolutionException>();
    }

    [Fact]
    public async Task Other_policy_names_fall_back_to_the_default_provider()
    {
        using var provider = Build();
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        (await policies.GetPolicyAsync("nevo:perm:reports.export")).Should().NotBeNull();
        (await policies.GetPolicyAsync("nevo:perm:Not Valid")).Should().BeNull();
        (await policies.GetPolicyAsync("unknown-policy")).Should().BeNull();
        (await policies.GetDefaultPolicyAsync()).Should().NotBeNull();
    }

    [Fact]
    public void RequirePermission_sets_the_policy_on_handlers_and_groups()
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        var handler = app.MapGet("/a", () => "ok").RequirePermission<ExportReportsPermission>();
        var group = app.MapGroup("/g");
        group.RequirePermission<ExportReportsPermission>();
        group.MapGet("/b", () => "ok");

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).ToList();
        endpoints.Should().HaveCount(2);
        foreach (var endpoint in endpoints)
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).Should().Contain("nevo:perm:reports.export");
        handler.Should().NotBeNull();
    }
}
