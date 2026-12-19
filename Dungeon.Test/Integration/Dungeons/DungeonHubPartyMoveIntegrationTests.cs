using System.Collections.Concurrent;
using System.Net.Http.Json;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonUseCase.GetDungeonMap;
using Dungeon.Application.Models;
using Dungeon.Contracts.V1;
using Dungeon.Presentation.Hubs;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>
/// Each member moves their own hero. Every member sees the same party state.
/// </summary>
public sealed class DungeonHubPartyMoveIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan BroadcastTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromMilliseconds(500);

    private static readonly (string Name, int Dx, int Dy)[] Directions =
    [
        ("north", 0, -1),
        ("east", 1, 0),
        ("south", 0, 1),
        ("west", -1, 0),
    ];

    private readonly Guid firstPlayer = Guid.NewGuid();
    private readonly Guid secondPlayer = Guid.NewGuid();
    private readonly List<HubConnection> connections = [];
    private TestDatabase? database;
    private DungeonWebApplicationFactory? factory;
    private Guid runId;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync($"dungeon_test_party_move_{Guid.NewGuid():N}");
        factory = new DungeonWebApplicationFactory(database.ConnectionString);
        runId = await StartPartyRunAsync(firstPlayer, secondPlayer);
    }

    [Fact]
    public async Task MoveHero_ThroughADoor_MovesOnlyTheCallerAndBroadcastsBothPositions()
    {
        // Arrange (AC-3.1, AC-3.2)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult start = (await JoinAsync(first)).Snapshot!;
        await JoinAsync(second);
        ConcurrentQueue<GetDungeonRunByIdResult> toFirst = Record(first, start.Turn);
        ConcurrentQueue<GetDungeonRunByIdResult> toSecond = Record(second, start.Turn);
        GetDungeonMapResult map = await MapAsync(start);
        DungeonRoomResult startRoom = map.Rooms.Single(room => room.Id == start.CurrentRoomId);
        DungeonRoomResult target = map
            .Rooms.Where(room => startRoom.ConnectedRoomIds.Contains(room.Id))
            .OrderBy(room =>
                FindPath(map, start.Hero, tile => tile == (room.Center.X, room.Center.Y))?.Count
                ?? int.MaxValue
            )
            .First();
        List<string> path = FindPath(map, start.Hero, tile =>
            tile == (target.Center.X, target.Center.Y)
        )!;

        // Act: the first member walks to the next room.
        var floor = DungeonTestData.Generate(DungeonTestData.ReferenceSeed).Floors[0];
        int accepted = 0;
        GetDungeonRunByIdResult current = start;
        foreach (string step in path)
        {
            DungeonCommandResult result = await MoveAsync(first, step);
            result.Accepted.Should().BeTrue(result.Error?.Message);
            accepted++;
            current = result.Snapshot!;
            var hero = current.Heroes.Single(hero => hero.PlayerId == firstPlayer);
            if (floor.GetRoomId(new(hero.X, hero.Y)) == target.Id)
            {
                break;
            }
        }

        // Assert: one DungeonStateChanged per accepted command, to every member.
        HeroStateResult moved = current.Heroes.Single(hero => hero.PlayerId == firstPlayer);
        floor.GetRoomId(new(moved.X, moved.Y)).Should().Be(target.Id);
        current
            .Heroes.Single(hero => hero.PlayerId == secondPlayer)
            .Should()
            .Be(start.Heroes.Single(hero => hero.PlayerId == secondPlayer));
        await WaitForAsync(toFirst, accepted);
        await WaitForAsync(toSecond, accepted);
        toFirst.Should().HaveCount(accepted);
        toSecond.Should().HaveCount(accepted);
        GetDungeonRunByIdResult seenByFirst = toFirst.Last();
        GetDungeonRunByIdResult seenBySecond = toSecond.Last();
        seenBySecond.Heroes.Should().BeEquivalentTo(seenByFirst.Heroes);
        seenBySecond.Hero.Should().Be(seenByFirst.Hero);
        seenBySecond.Turn.Should().Be(seenByFirst.Turn);
        seenBySecond.DiscoveredRoomIds.Should().Contain(target.Id);
    }

    [Fact]
    public async Task MoveHero_IntoAWall_IsRefusedWithAReasonAndTheGroupStaysPut()
    {
        // Arrange (AC-3.3, AC-3.4)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult start = (await JoinAsync(first)).Snapshot!;
        await JoinAsync(second);
        GetDungeonMapResult map = await MapAsync(start);
        // The second caller can receive its own ack before the first sees the move.
        // Observe setup from the start so the silence check counts only later notifications.
        ConcurrentQueue<GetDungeonRunByIdResult> toFirst = Record(first, start.Turn);
        var path = FindPath(map, start.Hero, tile => NextTo(map, tile, '#'))!;
        foreach (string step in path)
        {
            start = (await MoveAsync(second, step)).Snapshot!;
        }

        await WaitForAsync(toFirst, path.Count);
        toFirst.Should().HaveCount(path.Count);
        HeroStateResult walker = start.Heroes.Single(hero => hero.PlayerId == secondPlayer);
        string intoTheWall = Directions
            .First(move => map.Rows[walker.Y + move.Dy][walker.X + move.Dx] == '#')
            .Name;

        // Act: the second member tries to walk through the wall.
        DungeonCommandResult result = await MoveAsync(second, intoTheWall);

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Refused);
        result.Error.Message.Should().NotBeNullOrWhiteSpace();
        await Task.Delay(SilenceWindow, TestContext.Current.CancellationToken);
        toFirst.Should().HaveCount(path.Count);
        GetDungeonRunByIdResult after = (await JoinAsync(first)).Snapshot!;
        after.Turn.Should().Be(start.Turn);
        after.Heroes.Should().BeEquivalentTo(start.Heroes);
        after.CurrentRoomId.Should().Be(start.CurrentRoomId);
    }

    [Fact]
    public async Task MoveHero_TwoMembersAtTheSameTime_AreSerialisedWithAnExplicitAnswer()
    {
        // Arrange (AC-3.5)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult start = (await JoinAsync(first)).Snapshot!;
        await JoinAsync(second);
        string step = await FindStepOntoAsync(start, '.');

        // Act: two different commands, sent together.
        DungeonCommandResult[] results = await Task.WhenAll(
            MoveAsync(first, step),
            MoveAsync(second, step)
        );

        // Assert: each is accepted, or refused with a reason; the run counts only the accepted.
        results.Should().Contain(result => result.Accepted);
        results
            .Where(result => !result.Accepted)
            .Should()
            .OnlyContain(result =>
                (
                    result.Error!.Code == DungeonCommandErrorCodes.Conflict
                    || result.Error.Code == DungeonCommandErrorCodes.Refused
                ) && !string.IsNullOrWhiteSpace(result.Error.Message)
            );
        GetDungeonRunByIdResult a = (await JoinAsync(first)).Snapshot!;
        GetDungeonRunByIdResult b = (await JoinAsync(second)).Snapshot!;
        a.Turn.Should().Be(start.Turn + results.Count(result => result.Accepted));
        b.Turn.Should().Be(a.Turn);
        b.Hero.Should().Be(a.Hero);
    }

    [Fact]
    public async Task MoveHero_ReplayedByAnotherMember_ReturnsTheResultWithoutMovingAgain()
    {
        // Arrange (AC-3.6)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult start = (await JoinAsync(first)).Snapshot!;
        await JoinAsync(second);
        ConcurrentQueue<GetDungeonRunByIdResult> toFirst = Record(first, start.Turn);
        var request = new MoveHeroRequest(
            Guid.NewGuid(),
            runId,
            await FindStepOntoAsync(start, '.')
        );
        DungeonCommandResult accepted = await first.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            request,
            TestContext.Current.CancellationToken
        );
        await WaitForAsync(toFirst, 1);

        // Act
        DungeonCommandResult replay = await second.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            request,
            TestContext.Current.CancellationToken
        );

        // Assert
        replay.Accepted.Should().BeTrue();
        replay.CommandId.Should().Be(request.CommandId);
        replay.Snapshot!.Turn.Should().Be(accepted.Snapshot!.Turn);
        replay.Snapshot.Hero.Should().Be(accepted.Snapshot.Hero);
        await Task.Delay(SilenceWindow, TestContext.Current.CancellationToken);
        toFirst.Should().ContainSingle();
    }

    [Fact]
    public async Task JoinDungeon_AfterMissingAnEvent_ResynchronisesTheExactState()
    {
        // Arrange (AC-3.7): the second member drops out while the party moves on.
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult start = (await JoinAsync(first)).Snapshot!;
        await JoinAsync(second);
        await second.StopAsync(TestContext.Current.CancellationToken);
        GetDungeonRunByIdResult moved = (
            await MoveAsync(first, await FindStepOntoAsync(start, '.'))
        ).Snapshot!;

        // Act
        HubConnection back = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult resync = (await JoinAsync(back)).Snapshot!;

        // Assert
        resync.Turn.Should().Be(moved.Turn);
        resync.Hero.Should().Be(moved.Hero);
        resync.CurrentRoomId.Should().Be(moved.CurrentRoomId);
        resync.DiscoveredRoomIds.Should().Equal(moved.DiscoveredRoomIds);
        resync.VisitedTiles.Should().Be(moved.VisitedTiles);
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
            // A known dungeon: the same rooms and mobs on every run of the test.
            Seed = DungeonTestData.ReferenceSeed.ToString(),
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

    private Task<DungeonCommandResult> MoveAsync(HubConnection connection, string direction) =>
        connection.InvokeAsync<DungeonCommandResult>(
            nameof(DungeonHub.MoveHero),
            new MoveHeroRequest(Guid.NewGuid(), runId, direction),
            TestContext.Current.CancellationToken
        );

    private static ConcurrentQueue<GetDungeonRunByIdResult> Record(
        HubConnection connection,
        int afterTurn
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

    private static async Task WaitForAsync(
        ConcurrentQueue<GetDungeonRunByIdResult> received,
        int count
    )
    {
        using CancellationTokenSource timeout = new(BroadcastTimeout);
        while (received.Count < count && !timeout.IsCancellationRequested)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private async Task<GetDungeonMapResult> MapAsync(GetDungeonRunByIdResult run)
    {
        using HttpClient client = factory!.CreateClient();
        return (
            await client.GetFromJsonAsync<GetDungeonMapResult>(
                $"/api/v1/dungeons/{run.Seed}/map",
                TestContext.Current.CancellationToken
            )
        )!;
    }

    /// <summary>A direction from the party to a neighbouring tile drawn with this map character.</summary>
    private async Task<string> FindStepOntoAsync(GetDungeonRunByIdResult run, char tile)
    {
        GetDungeonMapResult map = await MapAsync(run);
        return Directions
            .First(move => map.Rows[run.Hero.Y + move.Dy][run.Hero.X + move.Dx] == tile)
            .Name;
    }

    private static bool NextTo(GetDungeonMapResult map, (int X, int Y) tile, char neighbour) =>
        Directions.Any(move => map.Rows[tile.Y + move.Dy][tile.X + move.Dx] == neighbour);

    /// <summary>Breadth-first search over floor, doors and grates, to the first tile that fits.</summary>
    private static List<string>? FindPath(
        GetDungeonMapResult map,
        PositionResult from,
        Func<(int X, int Y), bool> isGoal
    )
    {
        Dictionary<(int X, int Y), ((int X, int Y) Previous, string Step)> cameFrom = [];
        Queue<(int X, int Y)> queue = new([(from.X, from.Y)]);
        HashSet<(int X, int Y)> seen = [(from.X, from.Y)];
        while (queue.Count > 0)
        {
            (int X, int Y) current = queue.Dequeue();
            if (isGoal(current))
            {
                List<string> path = [];
                while (current != (from.X, from.Y))
                {
                    ((int X, int Y) previous, string step) = cameFrom[current];
                    path.Add(step);
                    current = previous;
                }

                path.Reverse();
                return path;
            }

            foreach ((string name, int dx, int dy) in Directions)
            {
                (int X, int Y) next = (current.X + dx, current.Y + dy);
                if (
                    next.Y < 0
                    || next.Y >= map.Rows.Count
                    || next.X < 0
                    || next.X >= map.Rows[next.Y].Length
                    || map.Rows[next.Y][next.X] is not ('.' or '+' or 'g')
                    || !seen.Add(next)
                )
                {
                    continue;
                }

                cameFrom[next] = (current, name);
                queue.Enqueue(next);
            }
        }

        return null;
    }
}
