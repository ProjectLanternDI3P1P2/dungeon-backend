using Dungeon.Application.Ports;
using Dungeon.Application.Services;
using FluentAssertions;

namespace Dungeon.Test.Features.PresenceUseCase;

public sealed class PartyPresenceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-16T12:00:00Z");
    private static readonly Guid PlayerId = Guid.NewGuid();

    [Theory]
    [InlineData(0, PartyPresence.Disconnected)]
    [InlineData(59, PartyPresence.Disconnected)]
    [InlineData(60, PartyPresence.Absent)]
    [InlineData(61, PartyPresence.Absent)]
    public void Of_DisconnectedMember_IsAbsentOnceTheGraceDelayIsOver(
        int secondsAway,
        string expected
    )
    {
        PlayerPresenceRecord record = new(PlayerId, false, Now.AddSeconds(-secondsAway));

        PartyPresence.Of(record, Now, PresenceRules.Default).Should().Be(expected);
    }

    [Fact]
    public void Of_MemberWithAnOpenConnection_IsConnected()
    {
        PlayerPresenceRecord record = new(PlayerId, true, null);

        PartyPresence.Of(record, Now, PresenceRules.Default).Should().Be(PartyPresence.Connected);
    }

    [Fact]
    public void Of_MemberWhoNeverJoined_IsNotJoined()
    {
        PartyPresence.Of(null, Now, PresenceRules.Default).Should().Be(PartyPresence.NotJoined);
    }

    [Fact]
    public void Of_ConfiguredDelay_IsUsed()
    {
        PlayerPresenceRecord record = new(PlayerId, false, Now.AddSeconds(-5));

        PartyPresence
            .Of(record, Now, new PresenceRules(TimeSpan.FromSeconds(10)))
            .Should()
            .Be(PartyPresence.Disconnected);
        PartyPresence
            .Of(record, Now, new PresenceRules(TimeSpan.FromSeconds(5)))
            .Should()
            .Be(PartyPresence.Absent);
    }
}
