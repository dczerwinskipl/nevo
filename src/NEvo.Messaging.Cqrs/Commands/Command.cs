using System.Diagnostics.CodeAnalysis;

namespace NEvo.Messaging.Cqrs.Commands;

[ExcludeFromCodeCoverage]
public record Command : Message
{
    public Command() : base() { }
    public Command(Guid id, DateTime createdAt) : base(id, createdAt) { }
}

/// <summary>A command that answers with what it made, such as the new version. It has exactly one handler.</summary>
[ExcludeFromCodeCoverage]
public abstract record Command<TResult> : Command, IMessage<TResult>
{
    public Command() : base() { }
    public Command(Guid id, DateTime createdAt) : base(id, createdAt) { }
}
