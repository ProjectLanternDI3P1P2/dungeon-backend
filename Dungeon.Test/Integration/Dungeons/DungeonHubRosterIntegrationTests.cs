using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonUseCase.GetDungeonMap;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Contracts.V1;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Presentation.Hubs;
using FluentAssertions;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>
/// A multiplayer party on the Hub: only the locked roster joins the run group, and every
/// member sees the same state (US-DUNGEON-15.2).
/// </summary>
public sealed class DungeonHubRosterIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan BroadcastTimeout = TimeSpan.FromSeconds(5);

    private readonly Guid firstPlayer = Guid.NewGuid();
    private readonly Guid secondPlayer = Guid.NewGuid();
    private readonly List<HubConnection> connections = [];
    private readonly FakeBag bag = new();
    private readonly SaveFailure saveFailure = new();
    private TestDatabase? database;
    private DungeonWebApplicationFactory? factory;
    private Guid runId;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync($"dungeon_test_hub_roster_{Guid.NewGuid():N}");
        var identity = new Mock<IPlayerIdentityClient>();
        identity
            .Setup(client =>
                client.ResolvePlayerIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(
                (string subject, CancellationToken _) =>
                    subject.StartsWith("keycloak:", StringComparison.Ordinal)
                    && Guid.TryParse(subject.AsSpan("keycloak:".Length), out Guid playerId)
                        ? playerId
                        : (Guid?)null
            );
        var maximums = new Mock<IHeroMaximumsClient>();
        maximums
            .Setup(client =>
                client.GetMaximumsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(new HeroMaximums(100, 60));
        var appearances = new Mock<IHeroAppearanceClient>();
        appearances
            .Setup(client =>
                client.GetAppearanceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(new HeroAppearance(1, "short", null, "warrior"));
        factory = new DungeonWebApplicationFactory(database.ConnectionString, services =>
            services
                .Replace(ServiceDescriptor.Singleton(identity.Object))
                .Replace(ServiceDescriptor.Singleton(maximums.Object))
                .Replace(ServiceDescriptor.Singleton(appearances.Object))
                .Replace(ServiceDescriptor.Singleton<IRewardClient>(bag))
                .ConfigureDbContext<DungeonDbContext>(options =>
                    options.AddInterceptors(saveFailure)
                )
        );
        runId = await StartPartyRunAsync(firstPlayer, secondPlayer);
    }

    [Fact]
    public async Task JoinDungeon_TwoMembers_BothGetTheSameAuthoritativeSnapshot()
    {
        // Arrange (AC-2.1, AC-2.2)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);

        // Act
        DungeonCommandResult firstJoin = await JoinAsync(first, runId);
        DungeonCommandResult secondJoin = await JoinAsync(second, runId);

        // Assert
        firstJoin.Accepted.Should().BeTrue();
        secondJoin.Accepted.Should().BeTrue();
        GetDungeonRunByIdResult a = firstJoin.Snapshot!;
        GetDungeonRunByIdResult b = secondJoin.Snapshot!;
        a.Id.Should().Be(runId);
        b.CurrentRoomId.Should().Be(a.CurrentRoomId);
        b.DiscoveredRoomIds.Should().Equal(a.DiscoveredRoomIds);
        b.OpenedChestElementIds.Should().Equal(a.OpenedChestElementIds);
        b.VisitedTiles.Should().Be(a.VisitedTiles);
        b.Hero.Should().Be(a.Hero);
        b.Turn.Should().Be(a.Turn);
    }

    [Fact]
    public async Task JoinDungeon_EachMember_GetsTheFlasksOfItsHeroBack()
    {
        // Arrange
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);

        // Act
        await JoinAsync(first, runId);
        await JoinAsync(second, runId);

        // Assert: one refill per member, for this run and the class of its hero.
        bag.Refills.Should().HaveCount(2);
        bag.Refills.Select(refill => refill.HeroId).Should().OnlyHaveUniqueItems();
        bag.Refills.Should()
            .OnlyContain(refill => refill.RunId == runId && refill.ClassCode == "warrior");
    }

    [Fact]
    public async Task JoinDungeon_RewardsDown_StillEntersTheRun()
    {
        // Arrange
        bag.RefillFails = true;
        HubConnection first = await ConnectAsync(firstPlayer);

        // Act
        DungeonCommandResult join = await JoinAsync(first, runId);

        // Assert
        join.Accepted.Should().BeTrue();
        join.Snapshot!.Id.Should().Be(runId);
    }

    [Fact]
    public async Task MoveHero_AcceptedForOneMember_ReachesEveryMemberOfTheGroup()
    {
        // Arrange (AC-2.6)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult run = (await JoinAsync(first, runId)).Snapshot!;
        await JoinAsync(second, runId);
        TaskCompletionSource<GetDungeonRunByIdResult> firstReceived = Listen(first, run.Turn);
        TaskCompletionSource<GetDungeonRunByIdResult> secondReceived = Listen(second);
        string direction = await FindFloorStepAsync(run);

        // Act
        DungeonCommandResult result = await first.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            new MoveHeroRequest(Guid.NewGuid(), runId, direction),
            TestContext.Current.CancellationToken
        );

        // Assert
        result.Accepted.Should().BeTrue();
        GetDungeonRunByIdResult toFirst = await firstReceived.Task.WaitAsync(
            BroadcastTimeout,
            TestContext.Current.CancellationToken
        );
        GetDungeonRunByIdResult toSecond = await secondReceived.Task.WaitAsync(
            BroadcastTimeout,
            TestContext.Current.CancellationToken
        );
        toFirst.Turn.Should().Be(1);
        toSecond.Turn.Should().Be(1);
        toSecond.Hero.Should().Be(toFirst.Hero);
    }

    [Fact]
    public async Task JoinDungeon_PlayerOutsideTheParty_IsForbiddenWithoutState()
    {
        // Arrange (AC-2.4, AC-2.5): a valid identity, but the roster is locked without them.
        HubConnection outsider = await ConnectAsync(Guid.NewGuid());

        // Act
        DungeonCommandResult result = await JoinAsync(outsider, runId);

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        result.Snapshot.Should().BeNull();
    }

    [Fact]
    public async Task MoveHero_FromAnOutsiderNamingTheRun_IsForbiddenAndBroadcastsNothing()
    {
        // Arrange (AC-2.3, AC-2.4): the outsider sends the DungeonId of its choosing.
        HubConnection member = await ConnectAsync(firstPlayer);
        await JoinAsync(member, runId);
        TaskCompletionSource<GetDungeonRunByIdResult> memberReceived = Listen(member);
        HubConnection outsider = await ConnectAsync(Guid.NewGuid());

        // Act
        DungeonCommandResult result = await outsider.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            new MoveHeroRequest(Guid.NewGuid(), runId, "east"),
            TestContext.Current.CancellationToken
        );

        // Assert
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        result.Snapshot.Should().BeNull();
        Func<Task> broadcast = () =>
            memberReceived.Task.WaitAsync(
                TimeSpan.FromMilliseconds(500),
                TestContext.Current.CancellationToken
            );
        await broadcast.Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task JoinDungeon_WithoutPlayerIdentity_IsForbidden()
    {
        // Arrange: no X-User-Id, as if the Gateway had been bypassed.
        HubConnection anonymous = await ConnectAsync(null);

        // Act
        DungeonCommandResult result = await JoinAsync(anonymous, runId);

        // Assert
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
    }

    [Fact]
    public async Task DrinkPotion_HurtHero_HealsOnlyTheCallerAndReachesTheParty()
    {
        // Arrange
        await HurtThePartyAsync(hp: 50);
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        await JoinAsync(first, runId);
        await JoinAsync(second, runId);
        TaskCompletionSource<GetDungeonRunByIdResult> secondReceived = Listen(second);

        // Act
        DungeonCommandResult result = await DrinkAsync(first, Guid.NewGuid());

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot!.Turn.Should().Be(0);
        (await ReadHpAsync(firstPlayer)).Should().Be(70);
        (await ReadHpAsync(secondPlayer)).Should().Be(50);
        GetDungeonRunByIdResult toSecond = await secondReceived.Task.WaitAsync(
            BroadcastTimeout,
            TestContext.Current.CancellationToken
        );
        toSecond.Heroes.Select(hero => hero.CurrentHp).Should().BeEquivalentTo([70, 50]);
    }

    [Fact]
    public async Task DrinkPotion_SavingFailsOnceThePotionIsTaken_TheRetryHealsWithoutASecondPotion()
    {
        // Arrange
        await HurtThePartyAsync(hp: 50);
        HubConnection first = await ConnectAsync(firstPlayer);
        await JoinAsync(first, runId);
        Guid commandId = Guid.NewGuid();
        saveFailure.Armed = true;

        // Act
        DungeonCommandResult failed = await DrinkAsync(first, commandId);
        int takenByTheFailure = bag.Taken;
        int? hpAfterTheFailure = await ReadHpAsync(firstPlayer);
        DungeonCommandResult retried = await DrinkAsync(first, commandId);
        DungeonCommandResult replayed = await DrinkAsync(first, commandId);

        // Assert
        failed.Accepted.Should().BeFalse();
        takenByTheFailure.Should().Be(1);
        hpAfterTheFailure.Should().Be(50);
        retried.Accepted.Should().BeTrue();
        replayed.Accepted.Should().BeTrue();
        (await ReadHpAsync(firstPlayer)).Should().Be(70);
        bag.Taken.Should().Be(1);
        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        var observations = await db
            .RunObservations.Where(row => row.RunId == runId)
            .Select(row => row.Data)
            .ToListAsync(TestContext.Current.CancellationToken);
        var effect = observations
            .Select(data => JsonSerializer.Deserialize<JsonElement>(data))
            .Single(row => row.GetProperty("event").GetString() == "D11");
        effect.GetProperty("use_id").GetGuid().Should().Be(commandId);
        effect.GetProperty("hp_before").GetInt32().Should().Be(50);
        effect.GetProperty("hp_after").GetInt32().Should().Be(70);
    }

    [Theory]
    [InlineData(true, 70, 1)]
    [InlineData(false, 90, 2)]
    public async Task DrinkPotion_TwiceAtTheSameTime_HealsOncePerPotionTaken(
        bool sameCommand,
        int expectedHp,
        int expectedPotions
    )
    {
        // Arrange: the same player on two connections.
        await HurtThePartyAsync(hp: 50);
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(firstPlayer);
        await JoinAsync(first, runId);
        await JoinAsync(second, runId);
        Guid commandId = Guid.NewGuid();
        bag.Hold();

        // Act: the second command arrives while the first one is still at Rewards.
        Task<DungeonCommandResult> one = DrinkAsync(first, commandId);
        await bag.Reached.WaitAsync(BroadcastTimeout, TestContext.Current.CancellationToken);
        Task<DungeonCommandResult> two = DrinkAsync(
            second,
            sameCommand ? commandId : Guid.NewGuid()
        );
        await WaitForABlockedCommandAsync();
        bag.Release();
        DungeonCommandResult[] results = await Task.WhenAll(one, two);

        // Assert
        results.Should().OnlyContain(result => result.Accepted);
        (await ReadHpAsync(firstPlayer)).Should().Be(expectedHp);
        bag.Taken.Should().Be(expectedPotions);
    }

    [Fact]
    public async Task DrinkPotion_WhileAnotherMemberMoves_BothApplyAndTheMoveShowsTheHealedHero()
    {
        // Arrange
        await HurtThePartyAsync(hp: 50);
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult run = (await JoinAsync(first, runId)).Snapshot!;
        await JoinAsync(second, runId);
        string direction = await FindFloorStepAsync(run);
        bag.Hold();

        // Act: the move reads the run before the potion is saved, then waits to save its own.
        Task<DungeonCommandResult> drink = DrinkAsync(first, Guid.NewGuid());
        await bag.Reached.WaitAsync(BroadcastTimeout, TestContext.Current.CancellationToken);
        Task<DungeonCommandResult> move = second.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            new MoveHeroRequest(Guid.NewGuid(), runId, direction),
            TestContext.Current.CancellationToken
        );
        await WaitForABlockedCommandAsync();
        bag.Release();

        // Assert: a fight opened by the move would start from this same read.
        (await drink).Accepted.Should().BeTrue();
        DungeonCommandResult moved = await move;
        moved.Accepted.Should().BeTrue();
        moved.Snapshot!.Turn.Should().Be(1);
        moved.Snapshot.Heroes.Select(hero => hero.CurrentHp).Should().BeEquivalentTo([70, 50]);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (HubConnection connection in connections)
        {
            await connection.DisposeAsync();
        }

        factory?.Dispose();
        if (database is not null)
            await database.DisposeAsync();
    }

    private Task<DungeonCommandResult> DrinkAsync(HubConnection connection, Guid commandId) =>
        connection.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.DrinkPotion),
            new DrinkPotionRequest(commandId, runId, FakeBag.PotionId),
            TestContext.Current.CancellationToken
        );

    private async Task HurtThePartyAsync(int hp)
    {
        await using AsyncServiceScope scope = factory!.Services.CreateAsyncScope();
        await scope
            .ServiceProvider.GetRequiredService<DungeonDbContext>()
            .Database.ExecuteSqlAsync(
                $"UPDATE \"DungeonRunParticipants\" SET \"CurrentHp\" = {hp}, \"CurrentMana\" = 60",
                TestContext.Current.CancellationToken
            );
    }

    private async Task<int?> ReadHpAsync(Guid playerId)
    {
        await using AsyncServiceScope scope = factory!.Services.CreateAsyncScope();
        DungeonRun run = await scope
            .ServiceProvider.GetRequiredService<DungeonDbContext>()
            .DungeonRuns.AsNoTracking()
            .SingleAsync(run => run.Id == runId, TestContext.Current.CancellationToken);
        return run.Participants.Single(member => member.PlayerId == playerId).CurrentHp;
    }

    /// <summary>Waits until PostgreSQL has a command of this test waiting for the lock of another.</summary>
    private async Task WaitForABlockedCommandAsync()
    {
        await using AsyncServiceScope scope = factory!.Services.CreateAsyncScope();
        DungeonDbContext dbContext = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        timeout.CancelAfter(BroadcastTimeout);
        while (
            await dbContext
                .Database.SqlQuery<int>(
                    $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'"
                )
                .SingleAsync(timeout.Token) == 0
        )
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>Stands for Rewards: a key takes one potion, then gets the same effects again.</summary>
    private sealed class FakeBag : IRewardClient
    {
        public static readonly Guid PotionId = Guid.NewGuid();

        private readonly HashSet<string> keys = [];
        private readonly TaskCompletionSource reached = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private TaskCompletionSource? held;

        public int Taken => keys.Count;

        /// <summary>The heroes whose flasks were refilled, with their run and class.</summary>
        public ConcurrentQueue<(Guid HeroId, Guid RunId, string ClassCode)> Refills { get; } =
            new();

        /// <summary>Rewards is down for the refills.</summary>
        public bool RefillFails { get; set; }

        public Task RefillRunFlasksAsync(
            Guid heroId,
            Guid runId,
            string classCode,
            Guid playerId,
            CancellationToken cancellationToken
        )
        {
            if (RefillFails)
            {
                throw new ServiceUnavailableException("Rewards");
            }

            Refills.Enqueue((heroId, runId, classCode));
            return Task.CompletedTask;
        }

        /// <summary>Completes when a first command is at Rewards.</summary>
        public Task Reached => reached.Task;

        public void Hold() => held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => held!.SetResult();

        public async Task<ConsumedPotion> UseRunConsumableAsync(
            Guid heroId,
            Guid itemInstanceId,
            ConsumableUse use,
            IReadOnlyCollection<PotionEffectKind> usefulEffects,
            CancellationToken cancellationToken
        )
        {
            lock (keys)
            {
                keys.Add(use.IdempotencyKey);
            }

            reached.TrySetResult();
            if (held is not null)
            {
                await held.Task.WaitAsync(cancellationToken);
            }

            return new ConsumedPotion([new PotionEffect(PotionEffectKind.RestoreHp, false, 20)]);
        }

        public Task<Dungeon.Application.Models.ChestLoot> GenerateChestLootAsync(
            Guid commandId,
            Guid dungeonRunId,
            Guid chestId,
            int floor,
            string difficulty,
            PartyMember? opener,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    /// <summary>Makes the next save fail, as a database that goes away would.</summary>
    private sealed class SaveFailure : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed)
            {
                return ValueTask.FromResult(result);
            }

            Armed = false;
            throw new TimeoutException("The database did not answer.");
        }
    }

    private async Task<Guid> StartPartyRunAsync(params Guid[] players)
    {
        using GrpcChannel channel = GrpcChannel.ForAddress(
            "http://localhost",
            new GrpcChannelOptions { HttpHandler = factory!.Server.CreateHandler() }
        );
        var client = new DungeonRunService.DungeonRunServiceClient(channel);
        CreateDungeonRunRequest request = new()
        {
            CommandId = Guid.NewGuid().ToString(),
            GameSessionId = Guid.NewGuid().ToString(),
            RequestedByPlayerId = players[0].ToString(),
            CreatorPlayerId = players[0].ToString(),
        };
        request.Participants.AddRange(
            players.Select(player => new DungeonRunParticipant
            {
                PlayerId = player.ToString(),
                HeroId = Guid.NewGuid().ToString(),
            })
        );

        CreateDungeonRunResponse response = await client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );
        return Guid.Parse(response.RunId);
    }

    /// <summary>Connects as the Gateway would forward a player: with their <c>X-User-Id</c>.</summary>
    private async Task<HubConnection> ConnectAsync(Guid? playerId)
    {
        TestServer server = factory!.Server;
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, DungeonHub.Route), options =>
            {
                if (playerId is { } id)
                {
                    options.Headers[DungeonHub.UserIdHeader] = Subject(id);
                }

                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    WebSocketClient client = server.CreateWebSocketClient();
                    if (playerId is { } wsId)
                    {
                        client.ConfigureRequest = request =>
                            request.Headers[DungeonHub.UserIdHeader] = Subject(wsId);
                    }

                    return await client.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();
        await connection.StartAsync(TestContext.Current.CancellationToken);
        connections.Add(connection);
        return connection;
    }

    private static string Subject(Guid playerId) => $"keycloak:{playerId}";

    private static Task<DungeonCommandResult> JoinAsync(HubConnection connection, Guid dungeonId) =>
        connection.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.JoinDungeon),
            new JoinDungeonRequest(dungeonId),
            TestContext.Current.CancellationToken
        );

    private static TaskCompletionSource<GetDungeonRunByIdResult> Listen(
        HubConnection connection,
        int afterTurn = -1
    )
    {
        TaskCompletionSource<GetDungeonRunByIdResult> received = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        connection.On<GetDungeonRunByIdResult>(
            nameof(IDungeonClient.DungeonStateChanged),
            snapshot =>
            {
                if (snapshot.Turn > afterTurn)
                    received.TrySetResult(snapshot);
            }
        );
        return received;
    }

    /// <summary>The start room is random: step onto whichever neighbouring tile is plain floor.</summary>
    private async Task<string> FindFloorStepAsync(GetDungeonRunByIdResult run)
    {
        using HttpClient client = factory!.CreateClient();
        GetDungeonMapResult map = (
            await client.GetFromJsonAsync<GetDungeonMapResult>(
                $"/api/v1/dungeons/{run.Seed}/map",
                TestContext.Current.CancellationToken
            )
        )!;
        return new[] { ("east", 1, 0), ("west", -1, 0), ("south", 0, 1) }
            .First(move => map.Rows[run.Hero.Y + move.Item3][run.Hero.X + move.Item2] == '.')
            .Item1;
    }
}
