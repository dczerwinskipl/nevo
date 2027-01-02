namespace NEvo.Messaging.Handling;

/// <summary>
/// Order values of the message-level pipeline stages. Lower values run further out.
/// </summary>
public static class MessageProcessingStage
{
    public const int Context = 100;
    public const int Observability = 200;
    public const int Authorization = 300;
    public const int Operation = 350;
    public const int TransactionRetry = 400;
    public const int Transaction = 500;
    public const int Inbox = 600;
    public const int Custom = 700;
}
