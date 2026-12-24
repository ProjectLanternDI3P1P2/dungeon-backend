using Dungeon.Domain.Entities;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Leaderboard.Contracts.Collection.V1;

namespace Dungeon.Application.Features.DungeonRunUseCase;

/// <summary>Start and end share the persisted run identity, with a separate delivery ID per fact.</summary>
internal static class RunCollectionEvent
{
    public static Actor ActorOf(RunParticipant member) =>
        new()
        {
            HeroId = member.HeroId.ToString("D"),
            PlayerId = member.PlayerId?.ToString("D")
                ?? throw new InvalidOperationException(
                    "Run collection requires a player per hero."
                ),
        };

    public static OutboxMessage Create(
        DungeonRun run,
        DateTimeOffset occurredAt,
        string eventType,
        Action<GameEventEnvelope> setPayload
    )
    {
        Guid messageId = Guid.NewGuid();
        var envelope = new GameEventEnvelope
        {
            EnvelopeVersion = 1,
            MessageId = messageId.ToString("D"),
            TransactionId = run.Id.ToString("D"),
            ProducerSquad = ProducerSquad.Dungeon,
            EventType = eventType,
            EventVersion = 1,
            OccurredAt = Timestamp.FromDateTimeOffset(occurredAt),
            CorrelationId = run.GameSessionId.ToString("D"),
            CausationId = run.Id.ToString("D"),
        };
        setPayload(envelope);
        IReadOnlyList<string> errors = GameEventContract.Validate(envelope);
        if (errors.Count != 0)
            throw new InvalidOperationException(string.Join(" ", errors));

        return new OutboxMessage
        {
            MessageId = messageId,
            RoutingKey = $"{envelope.EventType}.v{envelope.EventVersion}",
            OccurredAt = occurredAt,
            Body = envelope.ToByteArray(),
        };
    }
}
