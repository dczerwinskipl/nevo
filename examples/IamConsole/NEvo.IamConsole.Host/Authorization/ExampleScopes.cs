using NEvo.Authorization;

namespace NEvo.IamConsole.Host.Authorization;

internal static class ExampleScopes
{
    public static readonly ScopeDimension<string> Company = new("company");
}
