using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonUseCase.GetDungeonMap;
using Dungeon.Application.Ports;
using Dungeon.Contracts.V1;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Presentation.Hubs;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Google.Protobuf.WellKnownTypes;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using CombatOutcome = Dungeon.Contracts.V1.CombatOutcome;
using HeroFinalState = Dungeon.Contracts.V1.HeroFinalState;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>
/// A party in a fight (US-DUNGEON-15.4): one combat in Combat for the whole party, nothing
/// else happens in the run until Combat reports the outcome. Combat is faked.
/// </summary>
public sealed class DungeonHubSharedCombatIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan BroadcastTimeout = TimeSpan.FromSeconds(5);

    private readonly Guid firstPlayer = Guid.NewGuid();
    private readonly Guid secondPlayer = Guid.NewGuid();
    private readonly Guid[] heroes = [Guid.NewGuid(), Guid.NewGuid()];
    private readonly FakeCombatGateway combat = new();
    private readonly List<HubConnection> connections = [];
    private TestDatabase? database;
    private DungeonWebApplicationFactory? factory;
    private GrpcChannel? channel;
    private Guid runId;
    private Guid encounterId;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync($"dungeon_test_shared_combat_{Guid.NewGuid():N}");
        factory = new DungeonWebApplicationFactory(
            database.ConnectionString,
            services =>
            {
                services.RemoveAll<EncounterRules>();
                services.AddSingleton(new EncounterRules(EncounterMode.Combat, 1, 6));
                services.RemoveAll<ICombatGateway>();
                services.AddSingleton<ICombatGateway>(combat);
            }
        );
        channel = GrpcChannel.ForAddress(
            "http://localhost",
            new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() }
        );
        runId = await StartPartyRunAsync();
        encounterId = await WalkIntoTheBossAsync();
    }

    [Fact]
    public async Task JoinDungeon_PendingFight_OpensOneCombatForTheWholeParty()
    {
        // Act (AC-4.1, AC-4.2): both members join, the second asks for the fight again.
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult seenByFirst = (await JoinAsync(first)).Snapshot!;
        GetDungeonRunByIdResult seenBySecond = (await JoinAsync(second)).Snapshot!;
        DungeonCommandResult retry = await second.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.RetryEncounter),
            new RetryEncounterRequest(Guid.NewGuid(), runId),
            TestContext.Current.CancellationToken
        );

        // Assert
        CombatEncounterRequest call = combat.Calls.Should().ContainSingle().Which;
        call.EncounterId.Should().Be(encounterId);
        call.Heroes.Select(hero => hero.HeroId).Should().BeEquivalentTo(heroes);
        seenByFirst.Encounter!.CombatId.Should().Be(combat.CombatId);
        seenBySecond.Encounter!.CombatId.Should().Be(combat.CombatId);
        seenBySecond.Encounter.Status.Should().Be("active");
        retry.Accepted.Should().BeTrue();
        retry.Snapshot!.Encounter!.CombatId.Should().Be(combat.CombatId);
    }

    [Fact]
    public async Task MoveAndChest_DuringTheFight_AreRefusedWithAnExplicitReason()
    {
        // Arrange (AC-4.3, AC-4.4)
        HubConnection member = await ConnectAsync(firstPlayer);
        GetDungeonRunByIdResult run = (await JoinAsync(member)).Snapshot!;

        // Act
        DungeonCommandResult move = await member.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            new MoveHeroRequest(Guid.NewGuid(), runId, "north"),
            TestContext.Current.CancellationToken
        );
        using HttpClient rest = factory!.CreateClient();
        HttpResponseMessage chest = await rest.PostAsync(
            $"/api/v1/dungeon-runs/{runId}/chests/{Guid.NewGuid()}/open",
            null,
            TestContext.Current.CancellationToken
        );

        // Assert
        move.Accepted.Should().BeFalse();
        move.Error!.Code.Should().Be(DungeonCommandErrorCodes.InCombat);
        move.Error.Message.Should().Contain("combat");
        chest.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await JoinAsync(member)).Snapshot!.Turn.Should().Be(run.Turn);
    }

    [Fact]
    public async Task ReportCombatResult_Won_ResumesExplorationForEveryMember()
    {
        // Arrange (AC-4.5)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        await JoinAsync(first);
        await JoinAsync(second);
        ConcurrentQueue<GetDungeonRunByIdResult> toSecond = Record(second);
        ReportCombatResultRequest report = Report(CombatOutcome.Won);
        var client = new DungeonCombatService.DungeonCombatServiceClient(channel!);

        // Act
        await client.ReportCombatResultAsync(
            report,
            cancellationToken: TestContext.Current.CancellationToken
        );
        GetDungeonRunByIdResult settled = (await JoinAsync(first)).Snapshot!;
        report.CommandId = Guid.NewGuid().ToString();
        await client.ReportCombatResultAsync(
            report,
            cancellationToken: TestContext.Current.CancellationToken
        );
        DungeonCommandResult move = await first.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            new MoveHeroRequest(Guid.NewGuid(), runId, await FindFloorStepAsync(settled)),
            TestContext.Current.CancellationToken
        );

        // Assert: the second member saw the outcome; a duplicate report changed nothing.
        GetDungeonRunByIdResult broadcast = await WaitForFirstAsync(toSecond);
        broadcast.Encounter!.Outcome.Should().Be("won");
        broadcast.FloorBossDefeated.Should().BeTrue();
        move.Accepted.Should().BeTrue(move.Error?.Message);
        move.Snapshot!.Turn.Should().Be(settled.Turn + 1);
        combat.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task CombatUnavailable_LeavesAFailedFightThatARetryOpensWithTheSameKey()
    {
        // Arrange (AC-4.6)
        combat.FailNext = true;
        HubConnection member = await ConnectAsync(firstPlayer);

        // Act
        GetDungeonRunByIdResult failed = (await JoinAsync(member)).Snapshot!;
        DungeonCommandResult retry = await member.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.RetryEncounter),
            new RetryEncounterRequest(Guid.NewGuid(), runId),
            TestContext.Current.CancellationToken
        );

        // Assert: never cleared by default, and both calls carry the encounter id.
        failed.Encounter!.Status.Should().Be("failed");
        failed.Encounter.Outcome.Should().BeNull();
        retry.Snapshot!.Encounter!.Status.Should().Be("active");
        retry.Snapshot.Encounter.CombatId.Should().Be(combat.CombatId);
        combat.Calls.Should().HaveCount(2);
        combat.Calls.Select(call => call.EncounterId).Should().OnlyContain(id => id == encounterId);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (HubConnection connection in connections)
        {
            await connection.DisposeAsync();
        }

        channel?.Dispose();
        factory?.Dispose();
        if (database is not null)
            await database.DisposeAsync();
    }

    private async Task<Guid> StartPartyRunAsync()
    {
        var client = new DungeonRunService.DungeonRunServiceClient(channel!);
        CreateDungeonRunRequest request = new()
        {
            CommandId = Guid.NewGuid().ToString(),
            GameSessionId = Guid.NewGuid().ToString(),
            RequestedByPlayerId = firstPlayer.ToString(),
            CreatorPlayerId = firstPlayer.ToString(),
            Seed = DungeonTestData.ReferenceSeed.ToString(),
        };
        request.Participants.Add(
            new DungeonRunParticipant
            {
                PlayerId = firstPlayer.ToString(),
                HeroId = heroes[0].ToString(),
            }
        );
        request.Participants.Add(
            new DungeonRunParticipant
            {
                PlayerId = secondPlayer.ToString(),
                HeroId = heroes[1].ToString(),
            }
        );

        CreateDungeonRunResponse response = await client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );
        return Guid.Parse(response.RunId);
    }

    /// <summary>Walks the party into the boss of the first floor: a fight waits for Combat.</summary>
    private async Task<Guid> WalkIntoTheBossAsync()
    {
        await using AsyncServiceScope scope = factory!.Services.CreateAsyncScope();
        DungeonDbContext db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        DungeonRun run = await db.DungeonRuns.SingleAsync(TestContext.Current.CancellationToken);
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonFloor floor = dungeon.Floors[run.CurrentFloor];
        Position boss = floor.Elements.Single(element => element.Type == ElementType.Boss).Position;
        List<Direction> steps = DungeonTestData.FindPath(floor, run.HeroPosition, boss)!;
        foreach (Direction step in steps.SkipLast(1))
        {
            run.MoveHero(step, dungeon, MobRules.Default);
        }

        run.MoveHero(
            steps[^1],
            dungeon,
            MobRules.Default,
            new EncounterRules(EncounterMode.Combat, 1, 6)
        );
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return run.OpenEncounter!.Id;
    }

    private ReportCombatResultRequest Report(CombatOutcome outcome) =>
        new()
        {
            RunId = runId.ToString(),
            EncounterId = encounterId.ToString(),
            CommandId = Guid.NewGuid().ToString(),
            CombatId = combat.CombatId.ToString(),
            Outcome = outcome,
            EndedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow),
            Heroes =
            {
                new HeroFinalState { HeroId = heroes[0].ToString(), CurrentHp = 20 },
                new HeroFinalState { HeroId = heroes[1].ToString(), CurrentHp = 12 },
            },
        };

    private async Task<HubConnection> ConnectAsync(Guid playerId)
    {
        TestServer server = factory!.Server;
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(
                new Uri(server.BaseAddress, DungeonHub.Route),
                options =>
                {
                    options.Headers[DungeonHub.UserIdHeader] = playerId.ToString();
                    options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                    options.WebSocketFactory = async (context, cancellationToken) =>
                    {
                        WebSocketClient client = server.CreateWebSocketClient();
                        client.ConfigureRequest = request =>
                            request.Headers[DungeonHub.UserIdHeader] = playerId.ToString();
                        return await client.ConnectAsync(context.Uri, cancellationToken);
                    };
                }
            )
            .Build();
        await connection.StartAsync(TestContext.Current.CancellationToken);
        connections.Add(connection);
        return connection;
    }

    private Task<DungeonCommandResult> JoinAsync(HubConnection connection) =>
        connection.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.JoinDungeon),
            new JoinDungeonRequest(runId),
            TestContext.Current.CancellationToken
        );

    private static ConcurrentQueue<GetDungeonRunByIdResult> Record(HubConnection connection)
    {
        ConcurrentQueue<GetDungeonRunByIdResult> received = new();
        connection.On<GetDungeonRunByIdResult>(
            nameof(IDungeonClient.DungeonStateChanged),
            received.Enqueue
        );
        return received;
    }

    private static async Task<GetDungeonRunByIdResult> WaitForFirstAsync(
        ConcurrentQueue<GetDungeonRunByIdResult> received
    )
    {
        using CancellationTokenSource timeout = new(BroadcastTimeout);
        GetDungeonRunByIdResult? snapshot;
        while (!received.TryPeek(out snapshot))
        {
            await Task.Delay(20, timeout.Token);
        }

        return snapshot;
    }

    private async Task<string> FindFloorStepAsync(GetDungeonRunByIdResult run)
    {
        using HttpClient client = factory!.CreateClient();
        GetDungeonMapResult map = (
            await client.GetFromJsonAsync<GetDungeonMapResult>(
                $"/api/v1/dungeons/{run.Seed}/map",
                TestContext.Current.CancellationToken
            )
        )!;
        bool free(int x, int y) =>
            map.Rows[y][x] == '.'
            && !run.Mobs.Any(mob => mob.X == x && mob.Y == y)
            && !map.Elements.Any(element =>
                element.X == x && element.Y == y && element.Type == "boss"
            );
        return new[] { ("north", 0, -1), ("east", 1, 0), ("south", 0, 1), ("west", -1, 0) }
            .First(move => free(run.Hero.X + move.Item2, run.Hero.Y + move.Item3))
            .Item1;
    }

    /// <summary>Combat stand-in: records every CreateCombat and answers with one fight.</summary>
    private sealed class FakeCombatGateway : ICombatGateway
    {
        public Guid CombatId { get; } = Guid.NewGuid();

        public ConcurrentQueue<CombatEncounterRequest> Calls { get; } = new();

        public bool FailNext { get; set; }

        public Task<Guid> CreateCombatAsync(
            CombatEncounterRequest request,
            CancellationToken cancellationToken
        )
        {
            Calls.Enqueue(request);
            if (FailNext)
            {
                FailNext = false;
                throw new CombatUnavailableException("Combat is down.");
            }

            return Task.FromResult(CombatId);
        }
    }
}
