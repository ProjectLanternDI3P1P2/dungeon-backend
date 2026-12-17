using System.Net.Http.Json;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonUseCase.GetDungeonMap;
using Dungeon.Application.Ports;
using Dungeon.Contracts.V1;
using Dungeon.Presentation.Hubs;
using FluentAssertions;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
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
        factory = new DungeonWebApplicationFactory(database.ConnectionString, services =>
            services.Replace(ServiceDescriptor.Singleton(identity.Object))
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
    public async Task MoveHero_AcceptedForOneMember_ReachesEveryMemberOfTheGroup()
    {
        // Arrange (AC-2.6)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        GetDungeonRunByIdResult run = (await JoinAsync(first, runId)).Snapshot!;
        await JoinAsync(second, runId);
        TaskCompletionSource<GetDungeonRunByIdResult> firstReceived = Listen(first);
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

    private static TaskCompletionSource<GetDungeonRunByIdResult> Listen(HubConnection connection)
    {
        TaskCompletionSource<GetDungeonRunByIdResult> received = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        connection.On<GetDungeonRunByIdResult>(
            nameof(IDungeonClient.DungeonStateChanged),
            snapshot => received.TrySetResult(snapshot)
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
