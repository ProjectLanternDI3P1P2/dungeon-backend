using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;

namespace Dungeon.Test.Domain.Entities;

/// <summary>Each hero walks for itself, and the party goes down together (ADR-GLOB-013).</summary>
public sealed class DungeonRunPerHeroTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly PartyMember First = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly PartyMember Second = new(Guid.NewGuid(), Guid.NewGuid());
    private static readonly EncounterRules Combat = new(EncounterMode.Combat, 1, 6);

    private static (DungeonRun Run, GeneratedDungeon Dungeon) Room(params string[] inside)
    {
        string wall = new('#', inside[0].Length + 2);
        GeneratedDungeon dungeon = DungeonTestData.Arena(
            [wall, .. inside.Select(row => $"#{row}#"), wall],
            new RoomBounds(1, 1, inside[0].Length, inside.Length)
        );
        return (
            DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now, party: [First, Second]),
            dungeon
        );
    }

    private static RunParticipant Hero(DungeonRun run, PartyMember member) =>
        run.Participants.Single(participant => participant.HeroId == member.HeroId);

    // ---- leaving

    [Fact]
    public void Leave_AMember_TakesTheirHeroOutAndTheRunGoesOn()
    {
        (DungeonRun run, _) = Room("H.....");

        run.Leave(Second.PlayerId, Now).Should().BeTrue();

        run.Participants.Should().ContainSingle().Which.HeroId.Should().Be(First.HeroId);
        run.IsParticipant(Second.PlayerId).Should().BeFalse();
        run.HeroIds.Should().HaveCount(2, "the party the run started with sets the experience");
        run.Status.Should().Be(DungeonRunStatus.Active);
        run.Turn.Should().Be(1);
    }

    [Fact]
    public void Leave_Twice_ChangesNothingMore()
    {
        (DungeonRun run, _) = Room("H.....");

        run.Leave(Second.PlayerId, Now);
        run.Leave(Second.PlayerId, Now).Should().BeTrue();

        run.Turn.Should().Be(1);
    }

    [Fact]
    public void Leave_AnAbandonedRun_IsRefusedWithoutAChange()
    {
        (DungeonRun run, _) = Room("H.....");
        run.Abandon();

        run.Leave(Second.PlayerId, Now).Should().BeFalse();

        run.Participants.Should().HaveCount(2);
    }

    // ---- walking

    [Fact]
    public void EachHero_StartsAtTheEntranceAndWalksOnItsOwn()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");

        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);
        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);
        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: First.PlayerId);

        Hero(run, First).Position.Should().Be(new Position(2, 1));
        Hero(run, Second).Position.Should().Be(new Position(3, 1));
    }

    [Fact]
    public void AMove_NamingAPlayerOutsideTheParty_IsRefusedAndChangesNothing()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");
        int turn = run.Turn;

        Action act = () =>
            run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Guid.NewGuid());

        act.Should().Throw<NotRunParticipantException>();
        run.Turn.Should().Be(turn);
        run.Participants.Should().OnlyContain(hero => hero.Position == new Position(1, 1));
    }

    [Fact]
    public void TwoHeroes_MayShareATile()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");

        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: First.PlayerId);
        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);

        Hero(run, First).Position.Should().Be(Hero(run, Second).Position);
    }

    [Fact]
    public void EveryAcceptedStep_BumpsTheTurnWhoeverTakesIt()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");

        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: First.PlayerId);
        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);

        run.Turn.Should().Be(2);
    }

    [Fact]
    public void TheFogIsShared_AHeroSeesWhatTheOtherWalked()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");
        DungeonFloor floor = dungeon.Floors[0];

        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);
        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);

        run.HasVisited(new Position(3, 1), floor).Should().BeTrue();
        Hero(run, First).Position.Should().Be(new Position(1, 1));
    }

    // ---- mobs

    [Fact]
    public void AMob_HuntsTheHeroNearestToIt_NotTheFirstOne()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H......", ".......", "......z");
        // The first hero stays far in the corner; the second is level with the mob.
        Hero(run, Second).MoveTo(new Position(1, 3));

        MobTurn.Play(run, dungeon.Floors[0], MobRules.Default);

        // Toward the second hero it steps west; toward the first it would have stepped north.
        run.MobsInOrder()[0].Position.Should().Be(new Position(6, 3));
    }

    [Fact]
    public void AMob_IgnoresAGhost_AndHuntsTheLivingHero()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H......", ".......", "......z");
        Hero(run, Second).MoveTo(new Position(6, 3));
        Hero(run, Second).Keep(0, 0);

        MobTurn.Play(run, dungeon.Floors[0], MobRules.Default);

        // The ghost stands right next to the mob and nothing happens: it goes for the first hero.
        run.MobsInOrder()[0].Position.Should().Be(new Position(7, 2));
        run.MobsInOrder()[0].IsActive.Should().BeTrue();
    }

    [Fact]
    public void ContactWithAnyHero_KillsTheMobInStubMode()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....", "......", ".....z");
        Hero(run, Second).MoveTo(new Position(4, 3));

        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);

        run.MobsInOrder()[0].IsActive.Should().BeFalse();
    }

    [Fact]
    public void AStepIntoAMob_OpensOneFightFromTheStepperAndTheOthersAreNotMoved()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....", "......", ".....z");
        Hero(run, Second).MoveTo(new Position(5, 3));
        Position firstBefore = Hero(run, First).Position;

        run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, Second.PlayerId);

        run.OpenEncounter.Should().NotBeNull();
        run.OpenEncounter!.MobElementIds.Should().ContainSingle();
        Hero(run, Second)
            .Position.Should()
            .Be(new Position(5, 3), "the stepper stays where it stood");
        Hero(run, First).Position.Should().Be(firstBefore);
    }

    [Fact]
    public void WhileAFightIsOpen_NoLivingHeroMoves()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....", "......", ".....z");
        Hero(run, Second).MoveTo(new Position(5, 3));
        run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, Second.PlayerId);

        Action act = () =>
            run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, First.PlayerId);

        act.Should().Throw<EncounterInProgressException>();
    }

    // ---- ghosts

    [Fact]
    public void AGhost_WalksThroughAMobWithoutWakingAnyone()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.z...");
        Hero(run, Second).Keep(0, 0);
        Position mobBefore = run.MobsInOrder()[0].Position;

        run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, Second.PlayerId);
        run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, Second.PlayerId);

        Hero(run, Second)
            .Position.Should()
            .Be(new Position(3, 1), "the ghost went through the mob");
        run.MobsInOrder()[0].Position.Should().Be(mobBefore);
        run.MobsInOrder()[0].IsAggro.Should().BeFalse();
        run.OpenEncounter.Should().BeNull();
    }

    [Fact]
    public void AGhost_ShowsThePartyNothingNew()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");
        Hero(run, Second).Keep(0, 0);

        run.MoveHero(Direction.East, dungeon, MobRules.Default, playerId: Second.PlayerId);

        Hero(run, Second).Position.Should().Be(new Position(2, 1));
        run.HasVisited(new Position(2, 1), dungeon.Floors[0]).Should().BeFalse();
    }

    [Fact]
    public void AGhost_StaysPutWhileTheOthersFight()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....", "......", ".....z");
        Hero(run, First).MoveTo(new Position(5, 3));
        run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, First.PlayerId);
        Hero(run, Second).Keep(0, 0);

        Action act = () =>
            run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, Second.PlayerId);

        act.Should().Throw<EncounterInProgressException>();
    }

    [Fact]
    public void AGhost_CannotOpenAChest()
    {
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            dungeon,
            Now,
            party: [First, Second]
        );
        Hero(run, Second).Keep(0, 0);
        DungeonElement chest = dungeon.Floors[0].Elements.First(e => e.Type == ElementType.Item);

        Action act = () => run.OpenChest(chest.Id, dungeon, Now, Second.PlayerId);

        act.Should().Throw<GhostCannotInteractException>();
        run.OpenedChests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void ResolvingAFight_LeavesTheKnockedOutHeroAGhostAndNobodyRevives(int reportedHp)
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....", "......", ".....z");
        Hero(run, Second).MoveTo(new Position(5, 3));
        run.MoveHero(Direction.East, dungeon, MobRules.Default, Combat, Second.PlayerId);
        RunEncounter encounter = run.OpenEncounter!;
        Guid combatId = Guid.NewGuid();
        run.MarkEncounterCombatStarted(encounter.Id, combatId);

        run.ResolveEncounter(
            encounter.Id,
            combatId,
            EncounterOutcome.Won,
            [
                new HeroFinalState(First.HeroId, 40, 5, KnockedOut: false),
                new HeroFinalState(Second.HeroId, reportedHp, 0, KnockedOut: true),
            ],
            [.. encounter.MobElementIds],
            dungeon
        );

        Hero(run, Second).IsGhost.Should().BeTrue();
        Hero(run, First).IsGhost.Should().BeFalse();
        run.Status.Should().Be(DungeonRunStatus.Active);
    }

    // ---- the gate

    private static (DungeonRun Run, GeneratedDungeon Dungeon, Position Below) GateReady(
        params PartyMember[] party
    )
    {
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonFloor floor = dungeon.Floors[0];
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            dungeon,
            Now,
            party: party
        );
        DungeonTestData.WalkTo(
            run,
            dungeon,
            floor.Elements.Single(element => element.Type == ElementType.Boss).Position
        );
        run.DefeatFloorBoss(dungeon);
        Position below = DungeonTestData
            .PositionsOf(floor, CellType.Gate)
            .Single()
            .Step(Direction.South);
        return (run, dungeon, below);
    }

    private static void WalkTo(
        DungeonRun run,
        GeneratedDungeon dungeon,
        PartyMember who,
        Position target
    )
    {
        DungeonFloor floor = dungeon.Floors[run.CurrentFloor];
        Position from = Hero(run, who).Position;
        foreach (Direction direction in DungeonTestData.FindPath(floor, from, target)!)
        {
            run.MoveHero(direction, dungeon, MobRules.Default, playerId: who.PlayerId);
        }
    }

    [Fact]
    public void TheFirstHeroInTheGate_WaitsAndStartsTheCountdown()
    {
        (DungeonRun run, GeneratedDungeon dungeon, Position below) = GateReady(First, Second);
        WalkTo(run, dungeon, First, below);

        run.MoveHero(
            Direction.North,
            dungeon,
            MobRules.Default,
            playerId: First.PlayerId,
            now: Now
        );

        run.CurrentFloor.Should().Be(0);
        Hero(run, First).AtGate.Should().BeTrue();
        run.GateDeadline.Should().Be(Now + DungeonRun.GateWait);
        Action again = () =>
            run.MoveHero(
                Direction.South,
                dungeon,
                MobRules.Default,
                playerId: First.PlayerId,
                now: Now
            );
        again.Should().Throw<InvalidMoveException>().WithMessage("*waits in the gate*");
    }

    [Fact]
    public void TheOthersGetTenSecondsAndNotMore()
    {
        (DungeonRun run, GeneratedDungeon dungeon, Position below) = GateReady(First, Second);
        WalkTo(run, dungeon, First, below);
        run.MoveHero(
            Direction.North,
            dungeon,
            MobRules.Default,
            playerId: First.PlayerId,
            now: Now
        );

        run.ApplyGateDeadline(Now.AddSeconds(9), dungeon).Should().BeFalse();
        run.CurrentFloor.Should().Be(0);
        run.ApplyGateDeadline(Now.AddSeconds(10), dungeon).Should().BeTrue();

        run.CurrentFloor.Should().Be(1);
        run.GateDeadline.Should().BeNull();
        run.Participants.Should().OnlyContain(hero => hero.Position == dungeon.Floors[1].Entrance);
        run.Participants.Should().OnlyContain(hero => !hero.AtGate);
        run.IsFloorBossDefeated.Should().BeFalse();
    }

    [Fact]
    public void WhenEveryLivingHeroIsInTheGate_TheFloorChangesAtOnce()
    {
        (DungeonRun run, GeneratedDungeon dungeon, Position below) = GateReady(First, Second);
        WalkTo(run, dungeon, First, below);
        WalkTo(run, dungeon, Second, below);
        run.MoveHero(
            Direction.North,
            dungeon,
            MobRules.Default,
            playerId: First.PlayerId,
            now: Now
        );

        run.MoveHero(
            Direction.North,
            dungeon,
            MobRules.Default,
            playerId: Second.PlayerId,
            now: Now.AddSeconds(3)
        );

        run.CurrentFloor.Should().Be(1);
        run.Participants.Should().OnlyContain(hero => hero.Position == dungeon.Floors[1].Entrance);
        run.GateDeadline.Should().BeNull();
    }

    [Fact]
    public void ASoloHero_GoesDownAtOnce()
    {
        (DungeonRun run, GeneratedDungeon dungeon, Position below) = GateReady(First);
        WalkTo(run, dungeon, First, below);

        run.MoveHero(
            Direction.North,
            dungeon,
            MobRules.Default,
            playerId: First.PlayerId,
            now: Now
        );

        run.CurrentFloor.Should().Be(1);
    }

    [Fact]
    public void AGhostDoesNotHoldTheGate_AndIsCarriedDown()
    {
        (DungeonRun run, GeneratedDungeon dungeon, Position below) = GateReady(First, Second);
        Hero(run, Second).Keep(0, 0);
        WalkTo(run, dungeon, First, below);

        run.MoveHero(
            Direction.North,
            dungeon,
            MobRules.Default,
            playerId: First.PlayerId,
            now: Now
        );

        run.CurrentFloor.Should().Be(1);
        Hero(run, Second).Position.Should().Be(dungeon.Floors[1].Entrance);
    }

    [Fact]
    public void AGhost_CannotEnterTheGate()
    {
        (DungeonRun run, GeneratedDungeon dungeon, Position below) = GateReady(First, Second);
        Hero(run, Second).Keep(0, 0);
        Hero(run, Second).MoveTo(below);

        Action act = () =>
            run.MoveHero(
                Direction.North,
                dungeon,
                MobRules.Default,
                playerId: Second.PlayerId,
                now: Now
            );

        act.Should().Throw<InvalidMoveException>();
        run.CurrentFloor.Should().Be(0);
    }

    [Fact]
    public void TheGateStaysShutWhileTheBossStands()
    {
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            dungeon,
            Now,
            party: [First, Second]
        );
        Position gate = DungeonTestData.PositionsOf(dungeon.Floors[0], CellType.Gate).Single();
        Hero(run, First).MoveTo(gate.Step(Direction.South));

        Action act = () =>
            run.MoveHero(
                Direction.North,
                dungeon,
                MobRules.Default,
                playerId: First.PlayerId,
                now: Now
            );

        act.Should().Throw<InvalidMoveException>().WithMessage("*locked*");
        run.GateDeadline.Should().BeNull();
    }

    [Fact]
    public void ApplyGateDeadline_WithNoCountdown_DoesNothing()
    {
        (DungeonRun run, GeneratedDungeon dungeon) = Room("H.....");

        run.ApplyGateDeadline(Now.AddDays(1), dungeon).Should().BeFalse();
    }
}
