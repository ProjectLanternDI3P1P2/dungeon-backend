using System.Text.Json;
using System.Text.Json.Nodes;
using Dungeon.Application.Features.DungeonRunUseCase.AbandonDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.CloseGate;
using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;
using Dungeon.Application.Features.DungeonRunUseCase.LeaveDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.MoveHero;
using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Application.Features.EncounterUseCase.MarkEncounterCombatStarted;
using Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Application.Statistics;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.Services.Generation;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Leaderboard.Contracts.Collection.V1;
using Moq;
using Serilog.Core;

namespace Dungeon.Test.Features.Statistics;

public sealed class ExplorationEvidenceTests
{
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly Mock<IDungeonRunRepository> store = new();
    private readonly Mock<IDungeonProvider> maps = new();
    private readonly Mock<IClock> clock = new();
    private readonly List<OutboxMessage> outbox = [];
    private readonly List<string> observations = [];
    private readonly PartyMember lead = new(Guid.NewGuid(), Guid.NewGuid());
    private readonly PartyMember second = new(Guid.NewGuid(), Guid.NewGuid());
    private readonly MoveHeroCommandHandler move;
    private DungeonRun run = null!;
    private DateTimeOffset now = DateTimeOffset.UnixEpoch;

    public ExplorationEvidenceTests()
    {
        clock.SetupGet(c => c.UtcNow).Returns(() => now);
        store
            .Setup(r => r.Record(It.IsAny<RunObservation>()))
            .Callback<RunObservation>(row => observations.Add(row.Data));
        store
            .Setup(r => r.FindHeroesInActiveRunAsync(It.IsAny<IReadOnlyCollection<Guid>>(), token))
            .ReturnsAsync(Array.Empty<Guid>());
        store
            .Setup(r => r.ReadObservationsAsync(It.IsAny<Guid>()))
            .Returns(() => observations.ToAsyncEnumerable());
        store
            .Setup(r => r.AddOutboxMessage(It.IsAny<OutboxMessage>()))
            .Callback<OutboxMessage>(outbox.Add);
        store
            .Setup(r => r.AddAsync(It.IsAny<DungeonRun>(), token))
            .Callback<DungeonRun, CancellationToken>((value, _) => run = value)
            .Returns(Task.CompletedTask);
        store.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), token)).ReturnsAsync(() => run);
        var accepted = new HashSet<Guid>();
        store
            .Setup(r => r.TryRegisterCommandAsync(It.IsAny<DungeonCommandReceipt>(), token))
            .ReturnsAsync(
                (DungeonCommandReceipt receipt, CancellationToken _) =>
                    accepted.Add(receipt.CommandId)
            );
        move = new MoveHeroCommandHandler(
            store.Object,
            maps.Object,
            MobRules.Default,
            EncounterRules.Stub,
            clock.Object,
            Logger.None
        );
    }

    private async Task Start()
    {
        var seed = DungeonTestData.ReferenceSeed;
        var map = new GeneratedDungeon(
            seed,
            DungeonGenerator.CurrentVersion,
            DungeonSettings.Default,
            Enumerable.Range(0, 4).Select(Floor).ToArray()
        );
        maps.Setup(x => x.Get(seed, map.Settings, map.GeneratorVersion)).Returns(map);
        var handler = new CreateDungeonRunCommandHandler(
            store.Object,
            maps.Object,
            Mock.Of<ISeedGenerator>(),
            map.Settings,
            clock.Object
        );
        await handler.Handle(
            new CreateDungeonRunCommand(
                Guid.NewGuid(),
                Guid.NewGuid(),
                seed.ToString(),
                [lead, second],
                lead.PlayerId,
                lead.PlayerId
            ),
            token
        );
    }

    // Entrance, chest, boss, gate, wall, unreachable room with a second chest.
    private static DungeonFloor Floor(int index)
    {
        Room RoomAt(int id, int x, RoomType type) =>
            new(
                id,
                type,
                new RoomLayout(
                    new Position(x, 0),
                    new RoomBounds(x, 0, id == 1 ? 2 : 1, 1),
                    new Position(x, 0)
                ),
                1,
                [],
                templateId: $"template-{id}"
            );
        return new DungeonFloor(
            index,
            index == 3,
            new GridSize(6, 1),
            [
                CellType.Floor,
                CellType.Floor,
                CellType.Floor,
                CellType.Gate,
                CellType.Wall,
                CellType.Floor,
            ],
            [
                RoomAt(0, 0, RoomType.Start),
                RoomAt(1, 1, RoomType.Boss),
                RoomAt(2, 5, RoomType.Treasure),
            ],
            [
                new DungeonElement(Guid.NewGuid(), ElementType.Item, new Position(1, 0), 1),
                new DungeonElement(Guid.NewGuid(), ElementType.Boss, new Position(2, 0), 1),
                new DungeonElement(Guid.NewGuid(), ElementType.Item, new Position(5, 0), 2),
            ],
            new Position(0, 0)
        );
    }

    private Task<bool> Step(Guid? player = null, string direction = "east") =>
        move.Handle(
            new MoveHeroCommand(run.Id, direction, Guid.NewGuid(), player ?? lead.PlayerId),
            token
        );

    private async Task<Guid> DefeatBoss(
        bool knockout,
        TimeSpan wait = default,
        TimeSpan combat = default,
        bool confirmed = true,
        bool verified = false
    )
    {
        await Step();
        await Step();
        var encounter = run.OpenEncounter!;
        List<HeroFinalState> participants = [new HeroFinalState(lead.HeroId, 70, 51, false)];
        if (!run.Participants.Single(p => p.HeroId == second.HeroId).IsGhost)
            participants.Add(new HeroFinalState(second.HeroId, knockout ? 0 : 65, 5, knockout));
        var combatId = Guid.NewGuid();
        var open = new MarkEncounterCombatStartedCommandHandler(store.Object, clock.Object);
        var confirm = new MarkEncounterCombatStartedCommand(run.Id, encounter.Id, combatId);
        now += wait;
        if (confirmed)
            await open.Handle(confirm, token);
        now += combat;
        if (confirmed)
            await open.Handle(confirm, token);
        var report = new ResolveEncounterCommand(
            run.Id,
            encounter.Id,
            combatId,
            EncounterOutcome.Won,
            participants,
            verified ? [encounter.BossElementId!.Value] : [],
            now,
            StartedAt: verified ? now - combat : null,
            IsSimulated: verified ? false : null
        );
        var handler = new ResolveEncounterCommandHandler(
            store.Object,
            maps.Object,
            clock.Object,
            Logger.None
        );
        await handler.Handle(report, token);
        await handler.Handle(report, token);
        return report.CombatId;
    }

    private async Task<JsonElement[]> Finish()
    {
        var handler = new AbandonDungeonRunCommandHandler(store.Object, clock.Object);
        var abandon = new AbandonDungeonRunCommand(run.GameSessionId, run.Id);
        await handler.Handle(abandon, token);
        await handler.Handle(abandon, token);
        var batches = outbox.Where(m => m.RoutingKey == "dungeon.evidence-batch.v1").ToArray();
        var records = batches
            .SelectMany(m =>
            {
                var message = GameEventEnvelope.Parser.ParseFrom(m.Body);
                GameEventContract.Validate(message).Should().BeEmpty();
                return message.TypedEvidence.Records.Select(row =>
                    JsonSerializer.Deserialize<JsonElement>(CollectionRecords.WriteEvidence(row))
                );
            })
            .ToArray();
        var closure = records.Single(r => Code(r) == "D14");
        foreach (var stream in closure.GetProperty("streams").EnumerateArray())
        {
            var actual = records
                .Where(r => Code(r) == stream.GetProperty("kind").GetString())
                .ToArray();
            stream.GetProperty("count").GetInt32().Should().Be(actual.Length);
            stream.GetProperty("last_seq").GetInt32().Should().Be(actual.Length);
            actual
                .Select(e => e.GetProperty("stream_seq").GetInt32())
                .Should()
                .Equal(Enumerable.Range(1, actual.Length));
        }
        return records;
    }

    private static string Code(JsonElement row) => row.GetProperty("event").GetString()!;

    [Fact]
    public async Task PartyRun_PreservesPhysicalVisitsCombatAndClippedEffects()
    {
        await Start();
        Guid combat = await DefeatBoss(knockout: true);
        var actor = new Mock<IPlayerIdentityClient>();
        actor.Setup(a => a.ResolvePlayerIdAsync("lead", token)).ReturnsAsync(lead.PlayerId);
        var rewards = new Mock<IRewardClient>();
        var chest = maps
            .Object.Get(run.Seed, run.Settings, run.GeneratorVersion)
            .Floors[0]
            .Elements[0];
        Guid rewardId = Guid.NewGuid();
        rewards
            .Setup(r =>
                r.GenerateChestLootAsync(
                    ChestRewardCause.For(run.Id, 0, chest.Id),
                    run.Id,
                    chest.Id,
                    1,
                    "NORMAL",
                    lead,
                    token
                )
            )
            .ReturnsAsync(
                new ChestLoot(rewardId, run.Id, chest.Id, 1, "NORMAL", false, [], lead.HeroId)
            );
        var open = new OpenChestCommandHandler(
            store.Object,
            maps.Object,
            clock.Object,
            rewards.Object,
            actor.Object
        );
        var command = new OpenChestCommand(run.Id, chest.Id, Guid.NewGuid(), "lead");
        await open.Handle(command, token);
        await open.Handle(command, token);

        var use = new DrinkPotionCommand(run.Id, Guid.NewGuid(), "lead", Guid.NewGuid());
        var maximums = new Mock<IHeroMaximumsClient>();
        maximums
            .Setup(m => m.GetMaximumsAsync(lead.HeroId, token))
            .ReturnsAsync(new HeroMaximums(80, 60));
        rewards
            .Setup(r =>
                r.UseRunConsumableAsync(
                    lead.HeroId,
                    use.ItemInstanceId,
                    new ConsumableUse(run.Id, use.CommandId, lead.PlayerId),
                    It.IsAny<IReadOnlyCollection<PotionEffectKind>>(),
                    token
                )
            )
            .ReturnsAsync(
                new ConsumedPotion(
                    [
                        new PotionEffect(PotionEffectKind.RestoreHp, false, 40),
                        new PotionEffect(PotionEffectKind.RestoreMana, false, 30),
                    ],
                    now.AddSeconds(-1)
                )
            );
        var drink = new DrinkPotionCommandHandler(
            store.Object,
            actor.Object,
            maximums.Object,
            rewards.Object,
            clock.Object
        );
        await drink.Handle(use, token);
        (await drink.Handle(use, token)).Should().BeFalse();

        await Step(second.PlayerId);
        await Step();
        await Step();
        var rows = await Finish();
        var layout = rows.First(r => Code(r) == "D06");
        layout.GetProperty("rooms")[2].GetProperty("accessible").GetBoolean().Should().BeFalse();
        layout.GetProperty("chests")[1].GetProperty("accessible").GetBoolean().Should().BeFalse();
        var opened = rows.Single(r => Code(r) == "D05");
        opened.GetProperty("opener_hero_id").GetGuid().Should().Be(lead.HeroId);
        opened.GetProperty("reward_id").GetGuid().Should().Be(rewardId);
        opened.GetProperty("floor_number").GetInt32().Should().Be(1);
        rows.Single(r => Code(r) == "D09")
            .GetProperty("guardian_role")
            .GetString()
            .Should()
            .Be("floor");
        var effects = rows.Where(r => Code(r) == "D11").ToArray();
        effects.Should().HaveCount(2);
        effects[0].GetProperty("debited_at").GetDateTimeOffset().Should().Be(now.AddSeconds(-1));
        effects.Should().OnlyContain(e => e.GetProperty("use_id").GetGuid() == use.CommandId);
        effects[0].GetProperty("hp_after").GetInt32().Should().Be(80);
        effects[1].GetProperty("mana_after").GetInt32().Should().Be(60);
        var movements = rows.Where(r => Code(r) == "D08").ToArray();
        movements
            .Single(m => m.GetProperty("hero_id").GetGuid() == lead.HeroId)
            .GetProperty("steps")
            .GetArrayLength()
            .Should()
            .Be(3);
        movements
            .Single(m => m.GetProperty("hero_id").GetGuid() == second.HeroId)
            .GetProperty("steps")[0]
            .GetProperty("kind")
            .GetString()
            .Should()
            .Be("ghost");
        var transition = rows.Single(r => Code(r) == "D03");
        transition.GetProperty("from_floor_number").GetInt32().Should().Be(1);
        transition.GetProperty("to_floor_number").GetInt32().Should().Be(2);
        transition
            .GetProperty("participants")
            .EnumerateArray()
            .Count(p => p.GetProperty("is_ghost").GetBoolean())
            .Should()
            .Be(1);
        var closure = rows.Single(r => Code(r) == "D14");
        closure.GetProperty("complete").GetBoolean().Should().BeTrue();
        closure.GetProperty("expected_combat_ids")[0].GetGuid().Should().Be(combat);
    }

    [Fact]
    public async Task FourGuardians_OnlyTheLastIsFinalAndAllAcceptedCombatsAreExpected()
    {
        await Start();
        var combats = new List<Guid>();
        for (int floor = 1; floor <= 4; floor++)
        {
            combats.Add(await DefeatBoss(knockout: true));
            if (floor == 4)
                break;
            await Step();
            await Step();
        }

        var rows = await Finish();
        run.Status.Should().Be(DungeonRunStatus.Won);
        rows.Where(r => Code(r) == "D09")
            .Select(r => r.GetProperty("guardian_role").GetString())
            .Should()
            .Equal("floor", "floor", "floor", "final");
        var summary = rows.Single(r => Code(r) == "D14");
        summary
            .GetProperty("expected_combat_ids")
            .EnumerateArray()
            .Select(c => c.GetGuid())
            .Should()
            .Equal(combats);
        summary.GetProperty("complete").GetBoolean().Should().BeTrue();
        rows.Where(r => Code(r) == "D03")
            .Select(r => r.GetProperty("transition_seq").GetInt32())
            .Should()
            .Equal(1, 2, 3);
        rows.Where(r => Code(r) == "D08")
            .SelectMany(r => r.GetProperty("steps").EnumerateArray())
            .Select(s => s.GetProperty("seq").GetInt32())
            .Should()
            .Equal(Enumerable.Range(1, 10));
    }

    [Fact]
    public async Task AbandonWithUnsettledEncounter_LeavesCombatCoverageIncomplete()
    {
        await Start();
        await Step();
        await Step();
        var rows = await Finish();
        var summary = rows.Single(r => Code(r) == "D14");
        summary.GetProperty("expected_combat_ids").GetArrayLength().Should().Be(0);
        summary.GetProperty("complete").GetBoolean().Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GateDeadline_RecordsOneTransitionAndNoArtificialMovement(bool timer)
    {
        await Start();
        await DefeatBoss(knockout: false);
        await Step();
        await Step();
        now += DungeonRun.GateWait;
        if (timer)
            await new CloseGateCommandHandler(store.Object, maps.Object, clock.Object).Handle(
                new CloseGateCommand(run.Id),
                token
            );
        else
            await Step(second.PlayerId);
        var rows = await Finish();
        rows.Count(r => Code(r) == "D03").Should().Be(1);
        rows.Single(r => Code(r) == "D10")
            .GetProperty("hero_id")
            .GetGuid()
            .Should()
            .Be(lead.HeroId);
        Duration(Timeline(rows, lead.HeroId), "waiting").Should().Be(DungeonRun.GateWait);
        Duration(Timeline(rows, second.HeroId), "active").Should().Be(DungeonRun.GateWait);
        rows.Count(r => Code(r) == "D07" && r.GetProperty("entry_kind").GetString() == "gate")
            .Should()
            .Be(2);
        rows.Single(r => Code(r) == "D08")
            .GetProperty("hero_id")
            .GetGuid()
            .Should()
            .Be(lead.HeroId);
    }

    [Fact]
    public async Task LongExploration_ChunksStepsAndMessagesWithoutResettingHeroSequences()
    {
        await Start();
        for (int i = 0; i < 800; i++)
        {
            await Step();
            await Step(direction: "west");
        }

        var rows = await Finish();
        outbox.Count(m => m.RoutingKey == "dungeon.evidence-batch.v1").Should().BeGreaterThan(1);
        var steps = rows.Where(r => Code(r) == "D08")
            .SelectMany(r => r.GetProperty("steps").EnumerateArray());
        steps
            .Select(s => s.GetProperty("seq").GetInt32())
            .Should()
            .Equal(Enumerable.Range(1, 1600));
        rows.Where(r => Code(r) == "D07")
            .Select(r => r.GetProperty("movement_seq").GetInt32())
            .Max()
            .Should()
            .Be(1600);
    }

    private static JsonElement Stream(JsonElement[] rows, string code) =>
        rows.Single(r => Code(r) == "D14")
            .GetProperty("streams")
            .EnumerateArray()
            .Single(s => s.GetProperty("kind").GetString() == code);

    private static JsonElement[] Timeline(JsonElement[] rows, Guid hero, string policy = "1")
    {
        var activity = rows.Where(r =>
                Code(r) == "D13" && r.GetProperty("hero_id").GetGuid() == hero
            )
            .ToArray();
        activity
            .Select(r => r.GetProperty("interval_seq").GetInt32())
            .Should()
            .Equal(Enumerable.Range(1, activity.Length));
        for (int i = 0; i < activity.Length; i++)
        {
            var interval = activity[i];
            interval.GetProperty("policy_version").GetString().Should().Be(policy);
            var start = interval.GetProperty("started_at").GetDateTimeOffset();
            var end = interval.GetProperty("ended_at").GetDateTimeOffset();
            start
                .Should()
                .Be(
                    i == 0
                        ? DateTimeOffset.UnixEpoch
                        : activity[i - 1].GetProperty("ended_at").GetDateTimeOffset()
                );
            end.Should().BeAfter(start);
            interval.GetProperty("occurred_at").GetDateTimeOffset().Should().Be(end);
        }
        return activity;
    }

    private static TimeSpan Duration(JsonElement[] intervals, string state) =>
        intervals
            .Where(r => r.GetProperty("state").GetString() == state)
            .Aggregate(TimeSpan.Zero, (sum, r) =>
                sum
                + (
                    r.GetProperty("ended_at").GetDateTimeOffset()
                    - r.GetProperty("started_at").GetDateTimeOffset()
                )
            );

    [Fact]
    public async Task GateArrival_OrderIsPhysicalAndScopedToTheTransition()
    {
        await Start();
        await DefeatBoss(false);
        now += TimeSpan.FromMinutes(2);
        await Step();
        await Step();
        now += TimeSpan.FromSeconds(4);
        await Step(second.PlayerId);
        await Step(second.PlayerId);
        await Step(second.PlayerId);
        now += TimeSpan.FromSeconds(8);
        var rows = await Finish();
        var gates = rows.Where(r => Code(r) == "D10").ToArray();
        var transition = rows.Single(r => Code(r) == "D03").GetProperty("transition_id").GetGuid();
        gates
            .Select(g => g.GetProperty("hero_id").GetGuid())
            .Should()
            .Equal(lead.HeroId, second.HeroId);
        gates.Select(g => g.GetProperty("gate_seq").GetInt32()).Should().Equal(1, 2);
        gates
            .Should()
            .OnlyContain(g =>
                g.GetProperty("transition_id").GetGuid() == transition
                && g.GetProperty("floor_number").GetInt32() == 1
                && g.GetProperty("party_size").GetInt32() == 2
                && !g.GetProperty("is_ghost").GetBoolean()
            );
        gates[0]
            .GetProperty("occurred_at")
            .GetDateTimeOffset()
            .Should()
            .Be(DateTimeOffset.UnixEpoch.AddMinutes(2));
        Stream(rows, "D10").GetProperty("complete").GetBoolean().Should().BeTrue();
        Stream(rows, "D13").GetProperty("complete").GetBoolean().Should().BeTrue();
        var first = Timeline(rows, lead.HeroId);
        first
            .Select(r => r.GetProperty("reason").GetString())
            .Should()
            .Equal("exploration", "gate", "exploration");
        Duration(first, "waiting").Should().Be(TimeSpan.FromSeconds(4));
        Duration(first, "active").Should().Be(TimeSpan.FromSeconds(128));
        Duration(Timeline(rows, second.HeroId), "waiting").Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public async Task DepartingHero_CancelsGateAndHasNoActivityAfterLeaving()
    {
        await Start();
        await DefeatBoss(false);
        now += TimeSpan.FromSeconds(5);
        await Step();
        await Step();
        now += TimeSpan.FromSeconds(3);
        var leave = new LeaveDungeonRunCommandHandler(store.Object, clock.Object);
        await leave.Handle(
            new LeaveDungeonRunCommand(run.GameSessionId, run.Id, lead.PlayerId),
            token
        );
        var left = now;
        now += TimeSpan.FromSeconds(8);
        await Step(second.PlayerId);
        await Step(second.PlayerId);
        await Step(second.PlayerId);
        var rows = await Finish();
        var gate = rows.Single(r => Code(r) == "D10");
        gate.GetProperty("hero_id").GetGuid().Should().Be(second.HeroId);
        gate.GetProperty("party_size").GetInt32().Should().Be(1);
        var first = Timeline(rows, lead.HeroId);
        first.Last().GetProperty("ended_at").GetDateTimeOffset().Should().Be(left);
        Duration(first, "waiting").Should().Be(TimeSpan.FromSeconds(3));
        Duration(Timeline(rows, second.HeroId), "active").Should().Be(TimeSpan.FromSeconds(16));
    }

    [Fact]
    public async Task WaitForCombatConfirmation_IsExcludedAndGhostRemainsASpectator()
    {
        await Start();
        now += TimeSpan.FromMinutes(3);
        await DefeatBoss(true, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(4));
        now += TimeSpan.FromMinutes(8);
        var rows = await Finish();
        var first = Timeline(rows, lead.HeroId);
        first
            .Select(r => r.GetProperty("reason").GetString())
            .Should()
            .Equal("exploration", "combat_start", "combat", "exploration");
        Duration(first, "waiting").Should().Be(TimeSpan.FromMinutes(5));
        Duration(first, "active").Should().Be(TimeSpan.FromMinutes(15));
        var other = Timeline(rows, second.HeroId);
        Duration(other, "ghost").Should().Be(TimeSpan.FromMinutes(8));
        Duration(other, "active").Should().Be(TimeSpan.FromMinutes(7));
        Stream(rows, "D13").GetProperty("complete").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task CombatReportBeforeOpeningReply_CertifiesTimingPhysicalContactAndLivingParty()
    {
        await Start();
        now += TimeSpan.FromMinutes(3);
        await DefeatBoss(
            true,
            TimeSpan.FromMinutes(5),
            TimeSpan.FromMinutes(4),
            confirmed: false,
            verified: true
        );
        now += TimeSpan.FromMinutes(8);
        await Step();
        await Step();
        var rows = await Finish();
        var first = Timeline(rows, lead.HeroId, "2");
        Duration(first, "waiting").Should().Be(TimeSpan.FromMinutes(5));
        Duration(first, "active").Should().Be(TimeSpan.FromMinutes(15));
        Stream(rows, "D13").GetProperty("complete").GetBoolean().Should().BeTrue();
        var contact = rows.Single(r => Code(r) == "D09");
        contact.GetProperty("contact_hero_id").GetGuid().Should().Be(lead.HeroId);
        contact.GetProperty("initiator_hero_id").GetGuid().Should().Be(lead.HeroId);
        var gate = rows.Single(r => Code(r) == "D10");
        gate.GetProperty("party_size").GetInt32().Should().Be(2);
        gate.GetProperty("living_party_size").GetInt32().Should().Be(1);
        var closure = rows.Single(r => Code(r) == "D14");
        closure.GetProperty("is_simulated").GetBoolean().Should().BeFalse();
        var message = outbox.Single(m => m.RoutingKey == "dungeon.combat-resolved.v1");
        var boss = Progression
            .Combat.V1.CombatResolved.Parser.ParseFrom(message.Body)
            .DefeatedMonsters.Single();
        boss.IsBoss.Should().BeTrue();
        boss.IsMiniBoss.Should().BeFalse();
        boss.IsFinalGuardian.Should().BeFalse();
    }

    [Fact]
    public async Task EffectAppliedWithoutAnObservation_PreventsCertification()
    {
        await Start();
        await DefeatBoss(false);
        run.DrinkPotion(
            lead.HeroId,
            [new PotionEffect(PotionEffectKind.RestoreHp, false, 10)],
            new HeroMaximums(80, 60)
        );
        var closure = (await Finish()).Single(r => Code(r) == "D14");
        closure.GetProperty("expected_effect_count").GetInt32().Should().Be(1);
        closure.GetProperty("complete").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task APreDeploymentRun_EmitsNoNewCoverageClaims()
    {
        await Start();
        for (int i = 0; i < observations.Count; i++)
        {
            var record = JsonNode.Parse(observations[i])!.AsObject();
            record.Remove("activity_policy_version");
            observations[i] = record.ToJsonString();
        }
        now += TimeSpan.FromMinutes(1);
        var rows = await Finish();
        rows.Single(r => Code(r) == "D14").GetProperty("streams").GetArrayLength().Should().Be(7);
        rows.Should().NotContain(r => Code(r) == "D10" || Code(r) == "D13");
    }

    [Fact]
    public async Task BackwardClock_InvalidatesOnlyActivityCoverage()
    {
        await Start();
        now += TimeSpan.FromMinutes(1);
        await DefeatBoss(false);
        now = DateTimeOffset.UnixEpoch;
        var rows = await Finish();
        Stream(rows, "D13").GetProperty("complete").GetBoolean().Should().BeFalse();
        Stream(rows, "D10").GetProperty("complete").GetBoolean().Should().BeTrue();
        rows.Single(r => Code(r) == "D14").GetProperty("complete").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task ResolvedWithoutConfirmation_LeavesOnlyActivityUnverified()
    {
        await Start();
        await DefeatBoss(false, combat: TimeSpan.FromSeconds(4), confirmed: false);
        now += TimeSpan.FromSeconds(10);
        var rows = await Finish();
        Stream(rows, "D13").GetProperty("complete").GetBoolean().Should().BeFalse();
        Stream(rows, "D10").GetProperty("complete").GetBoolean().Should().BeTrue();
        rows.Single(r => Code(r) == "D14").GetProperty("complete").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task GateStep_ReplayedWhileWaiting_ProducesOneArrival()
    {
        await Start();
        await DefeatBoss(false);
        await Step();
        var gate = new MoveHeroCommand(run.Id, "east", Guid.NewGuid(), lead.PlayerId);
        (await move.Handle(gate, token)).Should().BeTrue();
        (await move.Handle(gate, token)).Should().BeFalse();
        now += DungeonRun.GateWait;
        await Step(second.PlayerId);
        var rows = await Finish();
        rows.Single(r => Code(r) == "D10").GetProperty("gate_seq").GetInt32().Should().Be(1);
    }
}
