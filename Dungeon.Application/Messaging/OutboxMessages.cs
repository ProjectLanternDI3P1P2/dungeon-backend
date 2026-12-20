using Dungeon.Contracts.Events.V1;
using Dungeon.Domain.Entities;
using Google.Protobuf;

namespace Dungeon.Application.Messaging;

/// <summary>
/// Turns an integration message into an outbox row, saved in the transaction of the command
/// that caused it: the message leaves only once the change it reports is committed, and it is
/// sent again until RabbitMQ confirms it (ADR-GLOB-005).
/// </summary>
public static class OutboxMessages
{
    /// <summary>
    /// The row carries the same <see cref="MessageEnvelopeMessage"/> bytes and routing key as a
    /// direct publication, so consumers see no difference.
    /// </summary>
    public static OutboxMessage From(MessageEnvelope message)
    {
        MessageEnvelopeMessage envelope = new()
        {
            MessageId = message.MessageId.ToString(),
            CorrelationId = message.CorrelationId,
            CausationId = message.CausationId ?? string.Empty,
            Type = message.Type,
            Version = message.Version,
            OccurredAtUtc = message.OccurredAtUtc.ToString("O"),
            Producer = message.Producer,
            Payload = ByteString.CopyFrom(message.Payload.Span),
        };

        return new OutboxMessage
        {
            MessageId = message.MessageId,
            RoutingKey = RoutingKey(message),
            OccurredAt = message.OccurredAtUtc,
            Body = envelope.ToByteArray(),
        };
    }

    public static string RoutingKey(MessageEnvelope message) =>
        $"{message.Type}.v{message.Version}";
}
