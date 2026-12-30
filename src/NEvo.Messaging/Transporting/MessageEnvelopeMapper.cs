using NEvo.Messaging.Context;

namespace NEvo.Messaging.Transporting;

public class MessageEnvelopeMapper(IMessageSerializer messageSerializer) : IMessageEnvelopeMapper
{
    public Either<Exception, MessageEnvelope> ToMessageEnvelope(MessageEnvelopeDto messageEnvelopeDto)
        => messageSerializer
                .DeserializeMessage(messageEnvelopeDto.Payload, messageEnvelopeDto.MessageType)
                .Bind(RefuseInProcess)
                .Map(message => new MessageEnvelope(
                    message,
                    messageEnvelopeDto.Headers ?? []
                 ));

    public Either<Exception, MessageEnvelopeDto> ToMessageEnvelopeDTO(MessageEnvelope messageEnvelope)
        => RefuseInProcess(messageEnvelope.Message)
                .Bind(messageSerializer.Serialize)
                .Map(result => new MessageEnvelopeDto(
                    messageEnvelope.Message.Id,
                    result.MessageType,
                    result.Payload,
                    messageEnvelope.Headers ?? [],
                    null // TODO: get Partition Key
                ));

    // An envelope is how a message leaves or enters a host, and an in-process message does neither.
    private static Either<Exception, IMessage> RefuseInProcess(IMessage message)
        => message is IInProcessMessage
            ? new InvalidOperationException(
                $"'{InProcessMessage.TypeOf(message).FullName}' is an in-process message; it is neither sent to nor accepted from another host.")
            : Either<Exception, IMessage>.Right(message);
}
