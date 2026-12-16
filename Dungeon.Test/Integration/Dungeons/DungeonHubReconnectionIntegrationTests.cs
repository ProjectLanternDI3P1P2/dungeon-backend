using System.Collections.Concurrent;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Models;
using Dungeon.Application.Services;
using Dungeon.Contracts.V1;
using Dungeon.Presentation.Hubs;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Grpc.Net.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>
/// A member of the party loses the connection and comes back (US-DUNGEON-15.6). The grace
/// delay is shortened to keep the tests fast.
/// </summary>
public sealed class DungeonHubReconnectionIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BroadcastTimeout = TimeSpan.FromSeconds(10);
    private static readonly string[] Directions = ["north", "east", "south", "west"];

    private readonly Guid firstPlayer = Guid.NewGuid();
    private readonly Guid secondPlayer = Guid.NewGuid();
    private readonly List<HubConnection> connections = [];
    private TestDatabase? database;
    private DungeonWebApplicationFactory? factory;
    private Guid runId;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync($"dungeon_test_reconnect_{Guid.NewGuid():N}");
        factory = new DungeonWebApplicationFactory(
            database.ConnectionString,
            services =>
            {
                services.RemoveAll<PresenceRules>();
                services.AddSingleton(new PresenceRules(Grace));
            }
        );
        runId = await StartPartyRunAsync();
    }

    [Fact]
    public async Task JoinDungeon_EveryMember_IsSeenConnectedByThePartyAndTheOthersNotJoinedYet()
    {
        HubConnection first = await ConnectAsync(firstPlayer);

        GetDungeonRunByIdResult snapshot = (await JoinAsync(first)).Snapshot!;

        PresenceOf(snapshot, firstPlayer).Should().Be(PartyPresence.Connected);
        PresenceOf(snapshot, secondPlayer).Should().Be(PartyPresence.NotJoined);
        snapshot.Party.Should().HaveCount(2);
    }

    [Fact]
    public async Task MemberDropsAndComesBackInTime_ThePartySeesDisconnectedThenConnected()
    {
        // Arrange (AC-6.1, AC-6.2)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        await JoinAsync(first);
        await JoinAsync(second);
        ConcurrentQueue<GetDungeonRunByIdResult> toFirst = Record(first);

        // Act
        await second.StopAsync(TestContext.Current.CancellationToken);
        GetDungeonRunByIdResult dropped = await WaitForAsync(
            toFirst,
            snapshot => PresenceOf(snapshot, secondPlayer) == PartyPresence.Disconnected
        );
        DungeonCommandResult back = await JoinAsync(await ConnectAsync(secondPlayer));

        // Assert: full state back, no notice within the delay, the others see the return.
        GetDungeonRunByIdResult returned = await WaitForAsync(
            toFirst,
            snapshot => PresenceOf(snapshot, secondPlayer) == PartyPresence.Connected
        );
        dropped.Turn.Should().Be(returned.Turn);
        back.Accepted.Should().BeTrue();
        back.Notice.Should().BeNull();
        back.Snapshot!.Turn.Should().Be(dropped.Turn);
        back.Snapshot.Hero.Should().Be(dropped.Hero);
    }

    [Fact]
    public async Task MemberAwayLongerThanTheDelay_IsAbsentThePartyGoesOnAndTheReturnIsExplained()
    {
        // Arrange (AC-6.3, AC-6.4)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        await JoinAsync(first);
        await JoinAsync(second);
        ConcurrentQueue<GetDungeonRunByIdResult> toFirst = Record(first);

        // Act
        await second.StopAsync(TestContext.Current.CancellationToken);
        await WaitForAsync(
            toFirst,
            snapshot => PresenceOf(snapshot, secondPlayer) == PartyPresence.Absent
        );
        DungeonCommandResult move = await MoveAnywhereAsync(first);
        DungeonCommandResult back = await JoinAsync(await ConnectAsync(secondPlayer));

        // Assert
        move.Accepted.Should().BeTrue("the party never waits for an absent member");
        back.Accepted.Should().BeTrue();
        back.Notice.Should().Contain("party went on without you");
        back.Snapshot!.Turn.Should().Be(move.Snapshot!.Turn);
        back.Snapshot.Hero.Should().Be(move.Snapshot.Hero);
        PresenceOf(back.Snapshot, secondPlayer).Should().Be(PartyPresence.Connected);
    }

    [Fact]
    public async Task Outsider_CannotTakeTheSeatOfAnAbsentMember()
    {
        // Arrange (AC-6.5)
        HubConnection second = await ConnectAsync(secondPlayer);
        await JoinAsync(second);
        await second.StopAsync(TestContext.Current.CancellationToken);

        // Act
        DungeonCommandResult outsider = await JoinAsync(await ConnectAsync(Guid.NewGuid()));

        // Assert
        outsider.Accepted.Should().BeFalse();
        outsider.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        outsider.Snapshot.Should().BeNull();
    }

    [Fact]
    public async Task SeveralMembersDrop_EachComesBackToTheSameState()
    {
        // Arrange (AC-6.6)
        HubConnection first = await ConnectAsync(firstPlayer);
        HubConnection second = await ConnectAsync(secondPlayer);
        await JoinAsync(first);
        await JoinAsync(second);
        DungeonCommandResult move = await MoveAnywhereAsync(first);

        // Act: both drop, they come back in the reverse order.
        await first.StopAsync(TestContext.Current.CancellationToken);
        await second.StopAsync(TestContext.Current.CancellationToken);
        DungeonCommandResult secondBack = await JoinAsync(await ConnectAsync(secondPlayer));
        DungeonCommandResult firstBack = await JoinAsync(await ConnectAsync(firstPlayer));

        // Assert
        foreach (DungeonCommandResult back in new[] { secondBack, firstBack })
        {
            back.Accepted.Should().BeTrue();
            back.Snapshot!.Turn.Should().Be(move.Snapshot!.Turn);
            back.Snapshot.Hero.Should().Be(move.Snapshot.Hero);
        }

        PresenceOf(firstBack.Snapshot!, firstPlayer).Should().Be(PartyPresence.Connected);
        PresenceOf(firstBack.Snapshot!, secondPlayer).Should().Be(PartyPresence.Connected);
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

    private static string PresenceOf(GetDungeonRunByIdResult snapshot, Guid playerId) =>
        snapshot.Party.Single(member => member.PlayerId == playerId).Presence;

    private async Task<DungeonCommandResult> MoveAnywhereAsync(HubConnection connection)
    {
        foreach (string direction in Directions)
        {
            DungeonCommandResult move = await connection.InvokeAsync<DungeonCommandResult>(
                nameof(DungeonHub.MoveHero),
                new MoveHeroRequest(Guid.NewGuid(), runId, direction),
                TestContext.Current.CancellationToken
            );
            if (move.Accepted)
            {
                return move;
            }
        }

        throw new InvalidOperationException("The party cannot move from its start.");
    }

    private async Task<Guid> StartPartyRunAsync()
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

    private static async Task<GetDungeonRunByIdResult> WaitForAsync(
        ConcurrentQueue<GetDungeonRunByIdResult> received,
        Func<GetDungeonRunByIdResult, bool> isExpected
    )
    {
        using CancellationTokenSource timeout = new(BroadcastTimeout);
        while (true)
        {
            GetDungeonRunByIdResult? match = received.FirstOrDefault(isExpected);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(20, timeout.Token);
        }
    }
}
