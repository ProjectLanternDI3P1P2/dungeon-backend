using System.Collections.Concurrent;
using System.Text.Json;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Contracts.Events.V1;
using Dungeon.Contracts.V1;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Presentation.Hubs;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>
/// A chest opens once per run (US-DUNGEON-15.5), from the hub, for a party of two. Rewards is
/// faked: it records each cause key it is asked for.
/// </summary>
public sealed class DungeonHubChestIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan BroadcastTimeout = TimeSpan.FromSeconds(5);

    private readonly Guid firstPlayer = Guid.NewGuid();
    private readonly Guid secondPlayer = Guid.NewGuid();
    private readonly FakeRewardClient rewards = new();
    private readonly List<HubConnection> connections = [];
    private TestDatabase? database;
    private DungeonWebApplicationFactory? factory;
    private GrpcChannel? channel;
    private Guid runId;
    private Guid chestId;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync($"dungeon_test_chest_{Guid.NewGuid():N}");
        factory = new DungeonWebApplicationFactory(database.ConnectionString, services =>
        {
            services.RemoveAll<IRewardClient>();
            services.AddSingleton<IRewardClient>(rewards);
        });
        channel = GrpcChannel.ForAddress(
            "http://localhost",
            new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() }
        );
        runId = await StartPartyRunAsync();
        chestId = await WalkOntoTheChestAsync();
    }

    [Fact]
    public async Task OpenChest_ByTwoMembersAtOnce_OpensOnceAndEveryoneSeesIt()
    {
        // Arrange (AC-5.1, AC-5.2, AC-5.6)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        int turn = (await JoinAsync(first)).Snapshot!.Turn;
        await JoinAsync(second);
        ConcurrentQueue<GetDungeonRunByIdResult> toFirst = Record(first, turn);
        ConcurrentQueue<GetDungeonRunByIdResult> toSecond = Record(second, turn);

        // Act
        DungeonCommandResult[] answers = await Task.WhenAll(
            OpenAsync(first, Guid.NewGuid()),
            OpenAsync(second, Guid.NewGuid())
        );

        // Assert: one opening, one Rewards call, the other member told why.
        DungeonCommandResult opened = answers
            .Should()
            .ContainSingle(answer => answer.Accepted)
            .Which;
        DungeonCommandResult refused = answers
            .Should()
            .ContainSingle(answer => !answer.Accepted)
            .Which;
        opened.Loot!.Items.Should().NotBeEmpty();
        opened.Snapshot!.Turn.Should().Be(turn + 1);
        refused.Error!.Code.Should().Be(DungeonCommandErrorCodes.Refused);
        refused.Error.Message.Should().Contain("already opened");
        refused.Loot.Should().BeNull();
        rewards.Causes.Should().ContainSingle();
        (await WaitForFirstAsync(toFirst)).OpenedChestElementIds.Should().Equal(chestId);
        (await WaitForFirstAsync(toSecond)).OpenedChestElementIds.Should().Equal(chestId);
    }

    [Fact]
    public async Task OpenChest_RewardsDown_StaysClosedAndTheSameCommandOpensItLater()
    {
        // Arrange (AC-5.4)
        rewards.FailNext = true;
        HubConnection member = await ConnectAsync(firstPlayer);
        await JoinAsync(member);
        Guid commandId = Guid.NewGuid();

        // Act
        DungeonCommandResult failed = await OpenAsync(member, commandId);
        GetDungeonRunByIdResult afterFailure = (await JoinAsync(member)).Snapshot!;
        DungeonCommandResult retried = await OpenAsync(member, commandId);
        DungeonCommandResult replayed = await OpenAsync(member, commandId);

        // Assert: never opened without loot, one cause key for every attempt.
        failed.Error!.Code.Should().Be(DungeonCommandErrorCodes.Unavailable);
        afterFailure.OpenedChestElementIds.Should().BeEmpty();
        retried.Accepted.Should().BeTrue(retried.Error?.Message);
        retried.Snapshot!.OpenedChestElementIds.Should().Equal(chestId);
        replayed.Accepted.Should().BeTrue(replayed.Error?.Message);
        replayed.Loot!.Items.Should().BeEquivalentTo(retried.Loot!.Items);
        replayed.Snapshot!.Turn.Should().Be(retried.Snapshot.Turn);
        rewards.Causes.Should().HaveCount(3);
        rewards.Causes.Distinct().Should().ContainSingle();
        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        var rows = await db
            .RunObservations.Where(o => o.RunId == runId)
            .Select(o => o.Data)
            .ToListAsync(TestContext.Current.CancellationToken);
        var chest = rows.Select(data => JsonSerializer.Deserialize<JsonElement>(data))
            .Single(row => row.GetProperty("event").GetString() == "D05");
        chest.GetProperty("opener_player_id").GetGuid().Should().Be(firstPlayer);
        chest.GetProperty("reward_command_id").GetGuid().Should().Be(rewards.Causes.First());
        var fact = await db.OutboxMessages.SingleAsync(
            m => m.RoutingKey == "dungeon.chest.opened.v1",
            TestContext.Current.CancellationToken
        );
        var legacy = ChestOpened.Parser.ParseFrom(
            MessageEnvelopeMessage.Parser.ParseFrom(fact.Body).Payload
        );
        legacy.CommandId.Should().Be(commandId.ToString());
        legacy.Floor.Should().Be(0);
        legacy.FloorNumber.Should().Be(1);
        legacy.ChestId.Should().Be(chestId.ToString());
        legacy.OpenerHeroId.Should().Be(chest.GetProperty("hero_id").GetString());
    }

    [Fact]
    public async Task OpenChest_WithoutJoining_IsForbidden()
    {
        HubConnection member = await ConnectAsync(firstPlayer);

        DungeonCommandResult answer = await OpenAsync(member, Guid.NewGuid());

        answer.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        rewards.Causes.Should().BeEmpty();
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

    private Task<DungeonCommandResult> OpenAsync(HubConnection connection, Guid commandId) =>
        connection.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.OpenChest),
            new OpenChestRequest(commandId, runId, chestId),
            TestContext.Current.CancellationToken
        );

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
        foreach (Guid player in new[] { firstPlayer, secondPlayer })
        {
            request.Participants.Add(
                new DungeonRunParticipant
                {
                    PlayerId = player.ToString(),
                    HeroId = Guid.NewGuid().ToString(),
                }
            );
        }

        CreateDungeonRunResponse response = await client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );
        return Guid.Parse(response.RunId);
    }

    /// <summary>Walks the party onto the chest of the first floor.</summary>
    private async Task<Guid> WalkOntoTheChestAsync()
    {
        await using AsyncServiceScope scope = factory!.Services.CreateAsyncScope();
        DungeonDbContext db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        DungeonRun run = await db.DungeonRuns.SingleAsync(TestContext.Current.CancellationToken);
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonFloor floor = dungeon.Floors[run.CurrentFloor];
        DungeonElement chest = floor.Elements.Single(element => element.Type == ElementType.Item);
        foreach (
            Direction step in DungeonTestData.FindPath(floor, run.HeroPosition, chest.Position)!
        )
        {
            run.MoveHero(step, dungeon, MobRules.Default, playerId: firstPlayer);
            run.MoveHero(step, dungeon, MobRules.Default, playerId: secondPlayer);
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return chest.Id;
    }

    private async Task<HubConnection> ConnectAsync(Guid playerId)
    {
        TestServer server = factory!.Server;
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, DungeonHub.Route), options =>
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
            })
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

    private static ConcurrentQueue<GetDungeonRunByIdResult> Record(
        HubConnection connection,
        int afterTurn = -1
    )
    {
        ConcurrentQueue<GetDungeonRunByIdResult> received = new();
        connection.On<GetDungeonRunByIdResult>(
            nameof(IDungeonClient.DungeonStateChanged),
            snapshot =>
            {
                // A delayed join notification can arrive before the first gameplay update.
                if (snapshot.Turn > afterTurn)
                    received.Enqueue(snapshot);
            }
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

    /// <summary>Rewards stand-in: idempotent on the cause key, like the real service.</summary>
    private sealed class FakeRewardClient : IRewardClient
    {
        private readonly ConcurrentDictionary<Guid, ChestLoot> generated = new();

        public ConcurrentQueue<Guid> Causes { get; } = new();

        public bool FailNext { get; set; }

        public Task<ConsumedPotion> UseRunConsumableAsync(
            Guid heroId,
            Guid itemInstanceId,
            ConsumableUse use,
            IReadOnlyCollection<PotionEffectKind> usefulEffects,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task RefillRunFlasksAsync(
            Guid heroId,
            Guid runId,
            string classCode,
            Guid playerId,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task<ChestLoot> GenerateChestLootAsync(
            Guid commandId,
            Guid dungeonRunId,
            Guid chestId,
            int floor,
            string difficulty,
            PartyMember? opener,
            CancellationToken cancellationToken
        )
        {
            Causes.Enqueue(commandId);
            if (FailNext)
            {
                FailNext = false;
                throw new RewardsUnavailableException("Rewards is down.");
            }

            bool alreadyGenerated = generated.ContainsKey(commandId);
            ChestLoot loot = generated.GetOrAdd(commandId, _ => new ChestLoot(
                Guid.NewGuid(),
                dungeonRunId,
                chestId,
                floor,
                difficulty,
                false,
                [new ChestLootItem(Guid.NewGuid(), "Lantern oil", "COMMON", 2)]
            ));
            return Task.FromResult(loot with { AlreadyGenerated = alreadyGenerated });
        }
    }
}
