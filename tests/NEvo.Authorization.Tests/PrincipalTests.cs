using FluentAssertions;
using Xunit;

namespace NEvo.Authorization.Tests;

public class PrincipalTests
{
    [Theory]
    [InlineData(PrincipalKind.User, "anna", "user:anna")]
    [InlineData(PrincipalKind.Service, "billing", "service:billing")]
    [InlineData(PrincipalKind.System, "job", "system:job")]
    [InlineData(PrincipalKind.User, "tenant:42:Anna", "user:tenant:42:Anna")]
    [InlineData(PrincipalKind.Service, ":leading", "service::leading")]
    [InlineData(PrincipalKind.User, "CaseSensitive", "user:CaseSensitive")]
    public void Key_round_trips_including_ids_with_colons(PrincipalKind kind, string id, string key)
    {
        var principal = new Principal(kind, id);

        principal.ToKey().Should().Be(key);
        Principal.ParseKey(key).Should().Be(principal);
    }

    [Fact]
    public void User_and_service_with_the_same_id_are_different_principals()
    {
        new Principal(PrincipalKind.User, "x").Should().NotBe(new Principal(PrincipalKind.Service, "x"));
        new Principal(PrincipalKind.User, "x").ToKey().Should().NotBe(new Principal(PrincipalKind.Service, "x").ToKey());
    }

    [Theory]
    [InlineData("")]
    [InlineData("user")]
    [InlineData("user:")]
    [InlineData(":x")]
    [InlineData("User:x")]
    [InlineData("robot:x")]
    public void ParseKey_rejects_malformed_keys(string key)
    {
        var act = () => Principal.ParseKey(key);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Empty_id_is_rejected()
    {
        var act = () => new Principal(PrincipalKind.User, "");

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Effective_identity_is_subject_when_present_otherwise_actor()
    {
        var actor = new Principal(PrincipalKind.Service, "svc");
        var subject = new Principal(PrincipalKind.User, "anna");

        ExecutionIdentity.For(actor).Effective.Should().Be(actor);
        (ExecutionIdentity.For(actor) with { Subject = subject }).Effective.Should().Be(subject);
        ExecutionIdentity.System("job").Actor.Should().Be(new Principal(PrincipalKind.System, "job"));
    }
}
