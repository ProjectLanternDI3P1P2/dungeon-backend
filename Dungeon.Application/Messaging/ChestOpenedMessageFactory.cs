using Dungeon.Contracts.Events.V1;
using Google.Protobuf;

namespace Dungeon.Application.Messaging;

public sealed record OpeningContext(
    Guid? HeroId,
    Guid? PlayerId,
    string RoomKey,
    Guid? CommandId,
    Guid RewardId
);

/// <summary>Creates the integration fact published after a chest is confirmed open.</summary>
public static class ChestOpenedMessageFactory
{
    public const string MessageType = "dungeon.chest.opened";
    public const int Version = 1;

    public static MessageEnvelope Create(
        Guid runId,
        Guid gameSessionId,
        string seed,
        int floor,
        Guid elementId,
        DateTimeOffset openedAt,
        OpeningContext? context = null
    )
    {
        ChestOpened payload = new()
        {
            RunId = runId.ToString(),
            GameSessionId = gameSessionId.ToString(),
            Seed = seed,
            Floor = floor,
            ElementId = elementId.ToString(),
            OpenedAtUtc = openedAt.ToString("O"),
        };

        if (context is not null)
        {
            payload.FloorNumber = (uint)(floor + 1);
            payload.RoomKey = context.RoomKey;
            payload.ChestId = elementId.ToString("D");
            payload.RewardId = context.RewardId.ToString("D");
            if (context.HeroId is { } hero)
                payload.OpenerHeroId = hero.ToString("D");
            if (context.PlayerId is { } player)
                payload.OpenerPlayerId = player.ToString("D");
            if (context.CommandId is { } command)
                payload.CommandId = command.ToString("D");
        }

        Guid messageId = Guid.NewGuid();
        return new MessageEnvelope(
            messageId,
            runId.ToString(),
            null,
            MessageType,
            Version,
            openedAt,
            "dungeon",
            payload.ToByteArray()
        );
    }
}
