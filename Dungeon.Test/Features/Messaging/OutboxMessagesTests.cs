using Dungeon.Application.Messaging;
using Dungeon.Contracts.Events.V1;
using Dungeon.Domain.Entities;
using FluentAssertions;

namespace Dungeon.Test.Features.Messaging;

public sealed class OutboxMessagesTests
{
    [Fact]
    public void From_ChestOpened_KeepsTheEnvelopeAndRoutingKeyConsumersRead()
    {
        // Arrange
        Guid runId = Guid.NewGuid();
        Guid chestId = Guid.NewGuid();
        DateTimeOffset openedAt = DateTimeOffset.Parse("2026-12-16T10:00:00Z");
        MessageEnvelope message = ChestOpenedMessageFactory.Create(
            runId,
            Guid.NewGuid(),
            "0KX4M2T9QZ7PA",
            2,
            chestId,
            openedAt
        );

        // Act
        OutboxMessage row = OutboxMessages.From(message);

        // Assert: the same wire format as the former direct publication.
        row.MessageId.Should().Be(message.MessageId);
        row.RoutingKey.Should().Be("dungeon.chest.opened.v1");
        row.OccurredAt.Should().Be(openedAt);
        row.PublishedAt.Should().BeNull();
        MessageEnvelopeMessage envelope = MessageEnvelopeMessage.Parser.ParseFrom(row.Body);
        envelope.MessageId.Should().Be(message.MessageId.ToString());
        envelope.CorrelationId.Should().Be(runId.ToString());
        envelope.Type.Should().Be("dungeon.chest.opened");
        envelope.Version.Should().Be(1);
        envelope.Producer.Should().Be("dungeon");
        ChestOpened payload = ChestOpened.Parser.ParseFrom(envelope.Payload);
        payload.ElementId.Should().Be(chestId.ToString());
        payload.Floor.Should().Be(2);
    }

    [Fact]
    public void From_MessageWithoutCause_LeavesTheCausationEmpty()
    {
        // Arrange: protobuf strings cannot be null.
        MessageEnvelope message = PlayerCreatedMessageFactory.Create(
            Guid.NewGuid(),
            "Ayla",
            5,
            50,
            100
        );

        // Act
        MessageEnvelopeMessage envelope = MessageEnvelopeMessage.Parser.ParseFrom(
            OutboxMessages.From(message).Body
        );

        // Assert
        envelope.CausationId.Should().BeEmpty();
        envelope.Type.Should().Be(PlayerCreatedMessageFactory.MessageType);
    }
}
