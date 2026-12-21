using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Tests.Context;

public class ReservedHeadersTests
{
    [Theory]
    [InlineData("nevo-auth-subject", true)]
    [InlineData("NEVO-AUTH-Subject", true)]
    [InlineData("nevo-auth-", true)]
    [InlineData("user-context", true)]
    [InlineData("User-Context", true)]
    [InlineData("CorrelationId", false)]
    [InlineData("x-nevo-auth-subject", false)]
    [InlineData("nevo-authx", false)]
    public void IsReserved_MatchesPrefixAndLegacyKey_CaseInsensitively(string key, bool expected)
        => ReservedHeaders.IsReserved(key).Should().Be(expected);

    [Fact]
    public void Strip_ReturnsCopyWithoutReservedKeys_AndTheRemovedNames()
    {
        var source = new Dictionary<string, string>
        {
            ["CorrelationId"] = "c", ["nevo-auth-A"] = "1", ["NEVO-AUTH-b"] = "2", ["user-context"] = "u",
        };

        var (headers, removed) = ReservedHeaders.Strip(source);

        headers.Should().BeEquivalentTo(new Dictionary<string, string> { ["CorrelationId"] = "c" });
        removed.Should().BeEquivalentTo("nevo-auth-A", "NEVO-AUTH-b", "user-context");
        source.Should().HaveCount(4);
        headers.Should().NotBeSameAs(source);
    }

    [Fact]
    public void AddMessages_RegistersAdmitAllPolicy_ThatCanBeOverridden()
    {
        var provider = new ServiceCollection().AddMessages().BuildServiceProvider();
        var policy = provider.GetRequiredService<IInboundHeaderPolicy>();

        policy.Admit(["nevo-auth-x"], Mock.Of<IMessageContext>()).IsRight.Should().BeTrue();

        var custom = Mock.Of<IInboundHeaderPolicy>();
        var overridden = new ServiceCollection().AddSingleton(custom).AddMessages().BuildServiceProvider();
        overridden.GetRequiredService<IInboundHeaderPolicy>().Should().BeSameAs(custom);
    }
}
