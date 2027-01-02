namespace NEvo.Messaging.Handling;

/// <summary>
/// Order values of the handler-level pipeline stages. Lower values run further out.
/// </summary>
public static class MessageProcessingHandlerStage
{
    public const int Observability = 100;
    public const int Authorization = 200;
    public const int Transaction = 300;
    public const int Operation = 350;
    public const int Inbox = 400;
    public const int Resilience = 500;
    public const int Custom = 600;
}
