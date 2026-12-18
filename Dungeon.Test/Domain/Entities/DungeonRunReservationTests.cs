using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;

namespace Dungeon.Test.Domain.Entities;

/// <summary>The run side of the saga that starts a run: reserve, then confirm or expire.</summary>
public class DungeonRunReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Start_PartyWithADeadline_WaitsForItsConfirmation()
    {
        // Act
        DungeonRun run = Reserved();

        // Assert
        run.ReservedUntil.Should().Be(Now.AddMinutes(5));
        run.ConfirmedAt.Should().BeNull();
        run.IsAwaitingConfirmation.Should().BeTrue();
        run.HasReservationExpired.Should().BeFalse();
    }

    [Fact]
    public void Reserve_SandboxRun_IsIgnored()
    {
        // Arrange
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now,
            sandboxHeroIds: [Guid.NewGuid()]
        );

        // Act: no party would ever confirm it.
        run.Reserve(Now.AddMinutes(5));

        // Assert
        run.ReservedUntil.Should().BeNull();
        run.IsAwaitingConfirmation.Should().BeFalse();
    }

    [Fact]
    public void Reserve_DeadlineNotAfterTheStart_IsRejected()
    {
        // Act
        Action act = () => Reserved(deadline: Now);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Reserve_RunAlreadyConfirmed_IsRejected()
    {
        // Arrange
        DungeonRun run = Reserved();
        run.ConfirmReservation(Now.AddMinutes(1));

        // Act: a confirmed run must not wait for its party again.
        Action act = () => run.Reserve(Now.AddMinutes(10));

        // Assert
        act.Should().Throw<InvalidOperationException>();
        run.IsAwaitingConfirmation.Should().BeFalse();
    }

    [Fact]
    public void ConfirmReservation_FirstJoin_ConfirmsOnceAndOnlyOnce()
    {
        // Arrange
        DungeonRun run = Reserved();

        // Act
        bool first = run.ConfirmReservation(Now.AddMinutes(1));
        bool second = run.ConfirmReservation(Now.AddMinutes(2));

        // Assert: only the first confirmation is announced.
        first.Should().BeTrue();
        second.Should().BeFalse();
        run.ConfirmedAt.Should().Be(Now.AddMinutes(1));
        run.IsAwaitingConfirmation.Should().BeFalse();
    }

    [Fact]
    public void ConfirmReservation_RunNeverReserved_HasNothingToConfirm()
    {
        // Arrange: started before the saga, or with the saga switched off.
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now,
            [new PartyMember(Guid.NewGuid(), Guid.NewGuid())]
        );

        // Act + Assert
        run.ConfirmReservation(Now).Should().BeFalse();
        run.ConfirmedAt.Should().BeNull();
    }

    [Fact]
    public void ConfirmReservation_AfterTheSweepAbandonedTheRun_IsRefused()
    {
        // Arrange
        DungeonRun run = Reserved();
        typeof(DungeonRun)
            .GetProperty(nameof(DungeonRun.Status))!
            .SetValue(run, DungeonRunStatus.Abandoned);

        // Act
        Action act = () => run.ConfirmReservation(Now.AddMinutes(6));

        // Assert: the heroes are already free, the run must not come back to life.
        run.HasReservationExpired.Should().BeTrue();
        act.Should().Throw<DungeonRunReservationExpiredException>();
        run.ConfirmedAt.Should().BeNull();
    }

    private static DungeonRun Reserved(DateTimeOffset? deadline = null)
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now,
            [new PartyMember(Guid.NewGuid(), Guid.NewGuid())]
        );
        run.Reserve(deadline ?? Now.AddMinutes(5));
        return run;
    }
}
