using System.Text.Json.Serialization;
using NEvo.Authorization;

namespace NEvo.ExampleApp.ServiceB.Api.ExampleDomain;

public sealed class RunServiceBCommands : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("serviceb.commands.run", "Run ServiceB commands");
}

[RequirePermission<RunServiceBCommands>]
public record ServiceBCommand : Command
{
    public string Foo { get; init; }

    [JsonConstructor]
    public ServiceBCommand(string foo) : base()
    {
        Foo = foo;
    }

    public ServiceBCommand(Guid id, DateTime createdAt, string foo) : base(id, createdAt)
    {
        Foo = foo;
    }
}