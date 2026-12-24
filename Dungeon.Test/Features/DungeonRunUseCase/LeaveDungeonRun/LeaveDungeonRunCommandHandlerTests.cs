using Dungeon.Application.Features.DungeonRunUseCase.LeaveDungeonRun;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Leaderboard.Contracts.Collection.V1;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.LeaveDungeonRun;

public sealed class LeaveDungeonRunCommandHandlerTests
{
    [Fact]
    public async Task Handle_LastStandingMemberLeaves_ReportsLossAtTheInstantOfDepartureOnce()
    {
        var token = TestContext.Current.CancellationToken;
        var departedAt = DateTimeOffset.UnixEpoch.AddDays(1);
        var ghost = new PartyMember(Guid.NewGuid(), Guid.NewGuid());
        var leaver = new PartyMember(Guid.NewGuid(), Guid.NewGuid());
        var run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            departedAt.AddMinutes(-10),
            [ghost, leaver]
        );
        run.Participants.Single(member => member.HeroId == ghost.HeroId).Keep(0, 0);
        var clock = new Mock<IClock>();
        clock.SetupSequence(c => c.UtcNow).Returns(departedAt).Returns(departedAt.AddSeconds(1));
        var repository = new Mock<IDungeonRunRepository>();
        repository
            .Setup(r => r.ReadObservationsAsync(run.Id))
            .Returns(AsyncEnumerable.Empty<string>());
        repository.Setup(r => r.GetByIdAsync(run.Id, token)).ReturnsAsync(run);
        List<OutboxMessage> messages = [];
        repository
            .Setup(r => r.AddOutboxMessage(It.IsAny<OutboxMessage>()))
            .Callback<OutboxMessage>(messages.Add);
        var handler = new LeaveDungeonRunCommandHandler(repository.Object, clock.Object);
        var command = new LeaveDungeonRunCommand(run.GameSessionId, run.Id, leaver.PlayerId);

        (await handler.Handle(command, token))
            .Should()
            .Be(new LeaveDungeonRunResult(true, departedAt));
        (await handler.Handle(command, token)).Should().Be(new LeaveDungeonRunResult(false, null));

        var message = messages.Should().ContainSingle().Which;
        message.OccurredAt.Should().Be(departedAt);
        var envelope = GameEventEnvelope.Parser.ParseFrom(message.Body);
        GameEventContract.Validate(envelope).Should().BeEmpty();
        envelope.OccurredAt.ToDateTimeOffset().Should().Be(departedAt);
        envelope.DungeonRunEnded.Outcome.Should().Be(RunOutcome.Lost);
        envelope
            .DungeonRunEnded.Participants.Should()
            .ContainSingle()
            .Which.HeroId.Should()
            .Be(ghost.HeroId.ToString("D"));
    }
}
