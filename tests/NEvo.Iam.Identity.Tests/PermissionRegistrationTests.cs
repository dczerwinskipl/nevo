using NEvo.Authorization;

namespace NEvo.Iam.Identity.Tests;

/// <summary>H20 (architecture §7g, DEC-31): the permissions of this package need AddNevoIamIdentity, or the MFA rule misses them.</summary>
public sealed class PermissionRegistrationTests
{
    [Fact]
    public async Task H20_ThePermissionsWithoutAddNevoIamIdentityFailTheStart()
    {
        var start = async () =>
        {
            await using var host = await IdentityHost.StartAsync(identityModule: false, identityPermissions: true);
        };

        var message = (await start.Should().ThrowAsync<AuthorizationConfigurationException>()).Which.Message;
        message.Should().Contain("AddNevoIamIdentity");
        foreach (var permission in new[] { ReadAccounts.Descriptor, ManageAccounts.Descriptor, ManageClients.Descriptor })
            message.Should().Contain(permission.Id.Value);
    }

    [Fact]
    public async Task H20_TheSameHostWithAddNevoIamIdentityStarts()
    {
        await using var host = await IdentityHost.StartAsync(identityModule: true, identityPermissions: true, seed: false);

        host.Client.Should().NotBeNull();
    }
}
